using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniversalPatcher.Testing;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>
/// Opens every synthetic image with the new engine and compares each value with what the original program
/// reported for the same image (tests/golden, recorded by tools/LegacyOracle).
/// </summary>
[Collection(EngineCollection.Name)]
public sealed class SegmentTests(EngineFixture engine) : IDisposable
{
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;
    public void Dispose() => CultureInfo.CurrentCulture = culture;

    public static TheoryData<string> CaseNames => new(SyntheticBin.Cases(Path.Combine(Repo.Root, "XML")).Select(c => c.Name));

    // An index above 2 GB, read from an empty file, fails with another error in a 32-bit program than in a 64-bit one.
    private const string IndexError32Bit = "Autodetect, line #: Arithmetic operation resulted in an overflow.";
    private const string IndexError64Bit = "Autodetect, line #: Index was outside the bounds of the array.";

    private static readonly string Golden = Path.Combine(Repo.Root, "tests", "golden");
    private static readonly Lazy<Dictionary<string, string>> InputHashes = new(() =>
        File.ReadLines(Path.Combine(Golden, "inputs.sha256")).Select(l => l.Split("  ")).ToDictionary(p => p[1], p => p[0]));

    [Fact]
    public void Every_case_has_a_recorded_result_and_every_result_has_a_case()
    {
        var recorded = Directory.GetFiles(Golden, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal);
        Assert.Equal(CaseNames.Select(c => c.Data).Order(StringComparer.Ordinal), recorded);
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    [Trait("Parity", "format:ext/bin")]
    [Trait("Parity", "format:ext/cal")]
    [Trait("Parity", "format:ext/ols")]
    [Trait("Parity", "format:ext/phz")]
    [Trait("Parity", "format:ext/tun")]
    [Trait("Parity", "engine:UniversalPatcher.AutoDetect")]
    [Trait("Parity", "engine:UniversalPatcher.AutoDetect.DetectGroup")]
    [Trait("Parity", "engine:UniversalPatcher.Crc16")]
    [Trait("Parity", "engine:UniversalPatcher.Crc32")]
    [Trait("Parity", "engine:UniversalPatcher.Ngc3Checksum")]
    public void Matches_the_original(string name)
    {
        // Some messages have numbers in the user's format. The recordings were made with the neutral one.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Golden, name + ".json")));
        JsonElement original = expected.RootElement;
        using var opened = engine.OpenSynthetic(name);
        PcmFile pcm = opened.Pcm;
        Assert.Equal(InputHashes.Value[original.GetProperty("file").GetString()!], Sha256(File.ReadAllBytes(opened.Path)));

        var differences = new List<string>();
        void Compare(string what, JsonElement want, Func<object?> read)
        {
            object? got;
            try { got = read(); }
            catch (Exception ex) { got = "!" + ex.GetType().Name; }
            string expectedText = want.ValueKind == JsonValueKind.String ? want.GetString()!.ReplaceLineEndings("\n") : want.GetRawText();
            string actualText = got switch { null => "null", bool b => b ? "true" : "false", string s => s.ReplaceLineEndings("\n"), _ => Convert.ToString(got)! };
            if (expectedText != actualText)
                differences.Add($"{what}: original \"{expectedText}\", new \"{actualText}\"");
        }

        Compare("size", original.GetProperty("size"), () => pcm.buf.Length);
        // The image inside a .cal, .tun, .phz or .ols. For a plain bin that is the file, compared above.
        if (original.TryGetProperty("openedSha256", out var openedHash))
            Compare("opened bytes", openedHash, () => Sha256(pcm.buf));
        if (original.TryGetProperty("maps", out var maps))
            Assert.Equal(maps.EnumerateArray().Select(m => m.GetString()), OlsText.Maps(pcm.Ols));
        else
            Assert.Null(pcm.Ols);
        Compare("configFile", original.GetProperty("configFile"), () => pcm.configFile);
        Compare("os", original.GetProperty("os"), () => pcm.OS);

        var segments = original.GetProperty("segments");
        Assert.Equal(segments.GetArrayLength(), pcm.Segments.Count);
        for (int i = 0; i < pcm.Segments.Count; i++)
        {
            SegmentConfig config = pcm.Segments[i];
            SegmentInfo? info = pcm.segmentinfos?[i];
            JsonElement segment = segments[i];
            void Field(string field, Func<object?> read) => Compare($"{config.Name}.{field}", segment.GetProperty(field), read);
            Field("name", () => config.Name);
            Field("hidden", () => config.Hidden);
            Field("missing", () => config.Missing);
            Field("pn", () => info!.PN);
            Field("ver", () => info!.Ver);
            Field("segNr", () => info!.SegNr);
            Field("address", () => info!.Address);
            Field("swapAddress", () => info!.SwapAddress);
            Field("size", () => info!.Size);
            Field("swapSize", () => info!.SwapSize);
            Field("cs1", () => info!.CS1);
            Field("cs1Calc", () => info!.CS1Calc);
            Field("cs2", () => info!.CS2);
            Field("cs2Calc", () => info!.CS2Calc);
            Field("cvn", () => info!.cvn);
            Field("stock", () => info!.Stock);
            Field("extraInfo", () => info!.ExtraInfo);
        }

        CompareReport(pcm, segments.EnumerateArray().ToList(), original.GetProperty("os").GetString()!);

        opened.Recording = true;
        Compare("needFix", original.GetProperty("fixed").GetProperty("needFix"), () => pcm.FixCheckSums());
        opened.Recording = false;
        Compare("fixed bytes", original.GetProperty("fixed").GetProperty("sha256"), () => Sha256(pcm.buf));
        var want = original.GetProperty("log").EnumerateArray().Select(l => l.GetString()!).ToList();
        var got = NormaliseLog(opened.Log, engine.DataFolder);
        for (int i = 0; i < Math.Max(want.Count, got.Count); i++)
        {
            string a = i < want.Count ? want[i] : "<nothing>", b = i < got.Count ? got[i] : "<nothing>";
            if (a != b && !(a == IndexError32Bit && b == IndexError64Bit))
            {
                differences.Add($"log line {i + 1}: original \"{a}\", new \"{b}\"");
                break;
            }
        }
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences.Take(12)));
    }

    /// <summary>What the new window shows has to say the same as the original's engine values.</summary>
    private static void CompareReport(PcmFile pcm, List<JsonElement> segments, string os)
    {
        BinReport report = BinReport.Create(pcm);
        Assert.Equal(pcm.Segments.Count > 0 && pcm.segmentinfos != null, report.Recognised);
        if (!report.Recognised)
        {
            Assert.Equal(pcm.configFile != "Unknown", report.PlatformFailed);
            return;
        }
        Assert.Equal((pcm.configFile, pcm.Segments[0].Version, os), (report.Platform, report.PlatformVersion, report.OS));
        Assert.Equal(segments.Where(s => s.GetProperty("missing").GetBoolean()).Select(s => s.GetProperty("name").GetString()), report.MissingSegments);
        segments = segments.Where(s => !s.GetProperty("missing").GetBoolean()).ToList();
        Assert.Equal(segments.Count, report.Segments.Count);
        for (int i = 0; i < segments.Count; i++)
        {
            SegmentReport shown = report.Segments[i];
            SegmentConfig config = pcm.Segments.Where(s => !s.Missing).ElementAt(i);
            string Text(string field) => segments[i].GetProperty(field).GetString()!.ReplaceLineEndings("\n") is var s && s.StartsWith('!') ? "" : s;
            Assert.Equal(
                (Text("name"), segments[i].GetProperty("hidden").GetBoolean(), Text("pn").Trim(), Text("ver").Trim(), Text("segNr").Trim(), Text("address"), Text("size")),
                (shown.Name, shown.Hidden, shown.PartNumber, shown.Version, shown.SegmentNumber, shown.Address, shown.Size));
            Assert.Equal(
                (Text("cvn"), Text("stock"), Text("eepromKey").Trim(), Text("extraInfo")),
                (shown.Cvn, shown.Stock, shown.EepromKey, shown.ExtraInfo.ReplaceLineEndings("\n")));
            Assert.Equal(Text("eepromKey").EndsWith("[Fail]"), shown.EepromKeyFailed);

            Assert.Equal(Expected("cs1", config.Checksum1Method), (shown.Checksum1.State, shown.Checksum1.Stored, shown.Checksum1.Calculated));
            Assert.Equal(Expected("cs2", config.Checksum2Method), (shown.Checksum2.State, shown.Checksum2.Stored, shown.Checksum2.Calculated));
            (ChecksumState, string, string) Expected(string cs, Upatcher.CSMethod method)
            {
                JsonElement ok = segments[i].GetProperty(cs + "Ok");
                string stored = Text(cs), right = Text(cs + "Calc");
                if (method == Upatcher.CSMethod.None)
                    return (ChecksumState.None, "", "");
                if (ok.ValueKind == JsonValueKind.String)
                    return (ChecksumState.Unreadable, "", "");
                if (right == "")    // The original compares a failed calculation like any other value and calls it a mismatch.
                    return (ChecksumState.Unreadable, ok.ValueKind == JsonValueKind.Null ? "" : stored, "");
                return ok.ValueKind switch
                {
                    JsonValueKind.True => (ChecksumState.Ok, stored, right),
                    JsonValueKind.False => (ChecksumState.Fail, stored, right),
                    _ => (ChecksumState.NotStored, "", right)
                };
            }

            string[] read = ["pn", "ver", "segNr", "address", "size", "extraInfo", "cvn", "stock", "cs1", "cs1Calc", "cs2", "cs2Calc"];
            Assert.Equal(read.Any(f => segments[i].GetProperty(f).GetString()!.StartsWith('!')), shown.Error != "");
        }
    }

    /// <summary>The same two replacements the recorder makes: the program folder and source line numbers.</summary>
    private static List<string> NormaliseLog(string log, string folder) =>
        // .NET Framework writes "Parameter name: x" on a line of its own, .NET 10 "(Parameter 'x')" after the message.
        Regex.Replace(log.ReplaceLineEndings("\n"), @" \(Parameter '(\w+)'\)(?=\n|$)", "\nParameter name: $1").TrimEnd('\n').Split('\n')
            .Select(l => Regex.Replace(l, Regex.Escape(folder) + @"[\\/]?(.*)", m => "<app>/" + m.Groups[1].Value.Replace('\\', '/')))
            .Select(l => Regex.Replace(l, @"\bline \d+:", "line #:"))
            // The original's text for two matching platforms does not say what is wrong, so the new one is different on purpose.
            .Select(l => l.StartsWith("More than one platform matches this file: ") ? "Illegal characters in path." : l).ToList();

    private static string Sha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}
