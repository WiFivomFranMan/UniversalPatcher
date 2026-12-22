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
public sealed class SegmentTests(EngineFixture engine)
{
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
    [Trait("Parity", "engine:UniversalPatcher.AutoDetect")]
    [Trait("Parity", "engine:UniversalPatcher.AutoDetect.DetectGroup")]
    [Trait("Parity", "engine:UniversalPatcher.Crc16")]
    [Trait("Parity", "engine:UniversalPatcher.Crc32")]
    [Trait("Parity", "engine:UniversalPatcher.Ngc3Checksum")]
    public void Matches_the_original(string name)
    {
        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Golden, name + ".json")));
        JsonElement original = expected.RootElement;
        using var opened = engine.OpenSynthetic(name);
        PcmFile pcm = opened.Pcm;
        Assert.Equal(InputHashes.Value[name + ".bin"], Sha256(File.ReadAllBytes(opened.Path)));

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

        // What the new window shows has to say the same as the engine values above.
        BinReport report = BinReport.Create(pcm);
        Assert.Equal(pcm.Segments.Count > 0 && pcm.segmentinfos != null, report.Recognised);
        if (report.Recognised)
        {
            Assert.Equal(segments.EnumerateArray().Count(s => !s.GetProperty("missing").GetBoolean()), report.Segments.Count);
            foreach (var (shown, segment) in report.Segments.Zip(segments.EnumerateArray()))
            {
                string Text(string field) => segment.GetProperty(field).GetString() is { } s && !s.StartsWith('!') ? s : "";
                static string State(JsonElement ok) => ok.ValueKind switch { JsonValueKind.True => "Ok", JsonValueKind.False => "Fail", JsonValueKind.Null => "None", _ => "error" };
                static string Shown(ChecksumState state) => state == ChecksumState.NotStored ? "None" : state.ToString();
                Assert.Equal(Text("name"), shown.Name);
                Assert.Equal(Text("pn").Trim(), shown.PartNumber);
                Assert.Equal(Text("ver").Trim(), shown.Version);
                Assert.Equal(Text("segNr").Trim(), shown.SegmentNumber);
                Assert.Equal(Text("address"), shown.Address);
                Assert.Equal(Text("size"), shown.Size);
                Assert.Equal(Text("cvn"), shown.Cvn);
                Assert.Equal(Text("stock"), shown.Stock);
                Assert.Equal(Text("eepromKey").Trim(), shown.EepromKey);
                Assert.Equal(State(segment.GetProperty("cs1Ok")).Replace("error", "None"), Shown(shown.Checksum1.State));
                Assert.Equal(State(segment.GetProperty("cs2Ok")).Replace("error", "None"), Shown(shown.Checksum2.State));
            }
        }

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
