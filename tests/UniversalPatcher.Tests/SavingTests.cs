using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniversalPatcher.Testing;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>Files written by the new engine against the ones the original wrote from the same image (tests/golden, "saves").</summary>
[Collection(EngineCollection.Name)]
public sealed class SavingTests(EngineFixture engine) : IDisposable
{
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;
    public void Dispose()
    {
        CultureInfo.CurrentCulture = culture;
        Upatcher.AppSettings.DisableAutoFixChecksum = false;
    }

    [Theory]
    [MemberData(nameof(SegmentTests.CaseNames), MemberType = typeof(SegmentTests))]
    public void Saved_files_match_the_original(string name)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        JsonElement original = SegmentTests.Recorded(name), fixLog = original.GetProperty("log");
        using var first = engine.OpenSynthetic(name);
        string folder = Path.Combine(Path.GetDirectoryName(first.Path)!, "saved");
        var differences = new List<string>();
        try
        {
            foreach (JsonProperty save in original.GetProperty("saves").EnumerateObject())
            {
                Directory.CreateDirectory(folder);
                bool inPlace = save.Name == "inPlace";
                string target = Path.Combine(folder, inPlace ? Path.GetFileName(first.Path) : "saved." + save.Name);
                if (inPlace)
                    File.Copy(first.Path, target);
                Upatcher.AppSettings.DisableAutoFixChecksum = !inPlace;
                using var opened = new OpenedBin(inPlace ? target : first.Path, first.Image, keepFile: true);
                int start = opened.Log.Length;
                opened.Recording = true;
                bool saved = BinFile.Save(opened.Pcm, target);
                opened.Recording = false;

                void Same(string what, object? want, object? got)
                {
                    if (!Equals(want, got))
                        differences.Add($"{save.Name}, {what}: original \"{want}\", new \"{got}\"");
                }
                bool isTarget = save.Value.GetProperty("isTarget").GetBoolean();
                Same("written to the chosen file", isTarget, opened.Pcm.FileName == target);
                Same("differs from its file", save.Value.GetProperty("modified").GetRawText(), opened.Pcm.BufModified() ? "true" : "false");
                bool stillModified = saved && BinFile.IsModified(opened.Pcm);
                Same("exists", save.Value.TryGetProperty("file", out var file), File.Exists(target));
                bool? readsBack = isTarget && File.Exists(target) ? ReadsBack(opened.Pcm, target) : null;
                if (File.Exists(target) && file.ValueKind == JsonValueKind.Array)
                {
                    // What only the original writes has to be added before comparing.
                    byte[]? image = inPlace && opened.Pcm.buf != null ? SegmentTests.WithWritesOfTheOriginal(opened.Pcm, original) : null;
                    if (image != null && !image.AsSpan().SequenceEqual(opened.Pcm.buf))
                        Write(opened.Pcm, image, target);
                    Same("contents", string.Join("\n", SegmentTests.Lines(file)), string.Join("\n", Contents(target)));
                }

                var got = SegmentTests.NormaliseLog(opened.Log[start..], engine.DataFolder);
                if (inPlace)
                {
                    var fixing = SegmentTests.NewMessages(SegmentTests.Lines(fixLog));
                    fixing = fixing.Skip(fixing.FindIndex(l => l.EndsWith("Fixing Checksums:")) + 1).ToList();
                    int from = got.FindIndex(l => l == "Fixing Checksums:");
                    SegmentTests.CompareLines(save.Name + " checksum fix", fixing, got.Skip(from + 1).Take(fixing.Count).ToList(), differences);
                    got = got.Skip(from + 1 + fixing.Count).ToList();
                }
                // The last line is the new engine's own: the original says nothing when the file cannot be read back the same.
                bool unreadable = got.LastOrDefault()?.EndsWith("reading it back gives different data. Do not use it.") ?? false;
                SegmentTests.CompareLines(save.Name + " log", SegmentTests.Lines(save.Value.GetProperty("log")), unreadable ? got.SkipLast(1).ToList() : got, differences);
                // Saving a file over itself keeps its name, so there only the original's log tells whether it was written.
                // It starts an error with an empty line.
                bool failed = SegmentTests.Lines(save.Value.GetProperty("log")).Contains("");
                Same("cannot be read back", readsBack == false, unreadable);
                Same("reported as saved", isTarget && !unreadable && !failed, saved);
                Same("still to be saved", false, stillModified);
                Directory.Delete(folder, true);
            }
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences.Take(12)));
    }

    /// <summary>
    /// Whether the saved file holds what is open. A .cal may leave out areas, which are FF when it is read. When reading, the
    /// engine takes the flash size to be a power of two, so an image of another size ends up at other addresses.
    /// </summary>
    private static bool ReadsBack(PcmFile pcm, string target)
    {
        if (!target.EndsWith(".cal") || pcm.buf.Length == 0)
            return true;
        if (!CalImageFile.IsCalFile(target))    // Too small to be recognised
            return false;
        CalImageFile.Load(target, out byte[] image);
        return image.Length == pcm.buf.Length && image.Zip(pcm.buf).All(b => b.First == b.Second || b.First == 0xFF);
    }

    /// <summary>Saves other data with the open file's format, without fixing checksums again.</summary>
    private static void Write(PcmFile pcm, byte[] image, string target)
    {
        byte[] fixedImage = pcm.buf;
        pcm.buf = image;
        Upatcher.AppSettings.DisableAutoFixChecksum = true;
        pcm.SaveBin(target);
        pcm.buf = fixedImage;
    }

    /// <summary>The same description of a file as the recorder makes.</summary>
    private static IEnumerable<string> Contents(string file)
    {
        byte[] data = File.ReadAllBytes(file);
        if (file.EndsWith(".tun") && data is [0x78, ..])
        {
            using var unpacked = new MemoryStream();
            using (var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress))
                zlib.CopyTo(unpacked);
            return ["unpacked " + SegmentTests.Sha256(unpacked.ToArray())];
        }
        if (data is not [(byte)'P', (byte)'K', ..])
            return [SegmentTests.Sha256(data)];
        using var zip = new ZipArchive(new MemoryStream(data));
        return zip.Entries.Select(e =>
        {
            using var stream = e.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            byte[] entry = copy.ToArray();
            if (e.Name.EndsWith(".json"))
                entry = Encoding.UTF8.GetBytes(Regex.Replace(Encoding.UTF8.GetString(entry), "(\"created\": )\"[^\"]*\"", "$1\"\""));
            return e.FullName + " " + SegmentTests.Sha256(entry);
        }).ToList();
    }
}
