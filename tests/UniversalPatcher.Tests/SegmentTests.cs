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

    /// <summary>The trait splits the cases in four, so four processes can share them ("-trait Part=1"). See tools/test.sh.</summary>
    public static IEnumerable<TheoryDataRow<string>> CaseNames =>
        SyntheticBin.Cases(Path.Combine(Repo.Root, "XML")).Select((c, i) => new TheoryDataRow<string>(c.Name).WithTrait("Part", (i % 4 + 1).ToString()));

    // An index above 2 GB, read from an empty file, fails with another error in a 32-bit program than in a 64-bit one.
    internal const string IndexError32Bit = "Autodetect, line #: Arithmetic operation resulted in an overflow.";
    internal const string IndexError64Bit = "Autodetect, line #: Index was outside the bounds of the array.";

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

        bool reached = original.GetProperty("fixed").GetProperty("needFix").GetBoolean();
        var want = NewMessages(Lines(original.GetProperty("log")));
        opened.Recording = true;
        bool needFix = pcm.FixCheckSums();
        opened.Recording = false;
        Assert.Equal(reached && want.Any(l => l.EndsWith("[Fixed]")), needFix);
        Compare("fixed bytes", original.GetProperty("fixed").GetProperty("sha256"), () => Sha256(WithWritesOfTheOriginal(pcm, original)));
        CompareLines("log", want, NormaliseLog(opened.Log, engine.DataFolder), differences);
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences.Take(12)));
    }

    /// <summary>The text about the file, first with everything in it and then with one switch at a time.</summary>
    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Info_text_matches_the_original(string name)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        JsonElement original = Recorded(name);
        using var opened = engine.OpenSynthetic(name);
        JsonElement info = original.GetProperty("info");
        List<string> Text(Action write)
        {
            int start = opened.Log.Length;
            opened.Recording = true;
            write();
            opened.Recording = false;
            return NormaliseLog(opened.Log[start..], engine.DataFolder);
        }

        var differences = new List<string>();
        // The original names the source file in front of an error.
        var all = Lines(info.GetProperty("all")).Select(l => l.Replace("frmPatcher, line #: ", "")).ToList();
        if (HasNoEepromData(original))  // Then the original shows two bytes from address 1 as the seed.
            all = all.Select(l => Regex.Replace(l, @"^( \S+ +)Seed: .* \[Fail\] $", "$1Eeprom data not found ")).ToList();
        CompareLines("info", all, Text(() => FileInfoText.LogFile(opened.Pcm, new FileInfoOptions())), differences);
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
        if (opened.Pcm.Segments.Count == 0 || HasNoEepromData(original) || Lines(info.GetProperty("all")).Any(l => l.Contains("frmPatcher, line #: ")))
            return;
        foreach (var (option, values) in new (string, FileInfoOptions)[]
        {
            ("chkRange", new() { Size = false, Checksum1 = false, Checksum2 = false }), ("chkSize", new() { Range = false, Checksum1 = false, Checksum2 = false }),
            ("chkCS1", new() { Range = false, Size = false, Checksum2 = false }), ("chkCS2", new() { Range = false, Size = false, Checksum1 = false })
        })
        {
            string text = string.Join("\n", Text(() => FileInfoText.LogSegments(opened.Pcm, values)));
            Assert.True(info.GetProperty(option).GetString() == Sha256(Encoding.UTF8.GetBytes(text)), option + " alone gives another text than the original:\n" + text);
        }
    }

    internal static JsonElement Recorded(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Golden, name + ".json"))).RootElement;
    internal static List<string> Lines(JsonElement list) => list.EnumerateArray().Select(l => l.GetString()!).ToList();

    internal static void CompareLines(string what, List<string> want, List<string> got, List<string> differences)
    {
        for (int i = 0; i < Math.Max(want.Count, got.Count); i++)
        {
            string a = i < want.Count ? want[i] : "<nothing>", b = i < got.Count ? got[i] : "<nothing>";
            if (a != b && !(a == IndexError32Bit && b == IndexError64Bit))
            {
                differences.Add($"{what}, line {i + 1}: original \"{a}\", new \"{b}\"");
                break;
            }
        }
    }

    // The original writes FFFF over a stored checksum when it cannot calculate the right one. The new program leaves it alone.

    private static IEnumerable<JsonElement> Segments(JsonElement original) => original.GetProperty("segments").EnumerateArray();
    internal static bool HasNoEepromData(JsonElement original) =>
        Segments(original).Any(s => s.GetProperty("eepromKey").GetString() != "" && s.GetProperty("pn").GetString() == "?");

    /// <summary>What the new program is expected to say where the original reports these writes as fixes.</summary>
    internal static List<string> NewMessages(List<string> log) =>
        log.Select(l => Regex.Replace(l, @"^ Checksum (\d): (\w+) => F{16} \[Fixed\]$", " Checksum $1: $2 [Cannot be calculated, not changed]")).ToList();

    /// <summary>The image after the checksum fix with those writes added, so the rest can be compared byte for byte.</summary>
    internal static byte[] WithWritesOfTheOriginal(PcmFile pcm, JsonElement original)
    {
        if (pcm.buf == null)
            return null!;
        byte[] image = (byte[])pcm.buf.Clone();
        int i = 0;
        foreach (JsonElement segment in Segments(original))
        {
            var addresses = pcm.segmentAddressDatas?[i++];
            foreach (var (cs, address) in new[] { ("cs1", addresses?.CS1Address), ("cs2", addresses?.CS2Address) })
                if (segment.GetProperty(cs + "Ok").ValueKind == JsonValueKind.False && segment.GetProperty(cs + "Calc").GetString() == "")
                    image.AsSpan((int)address!.Value.Address, address.Value.Bytes).Fill(0xFF);
        }
        return image;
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
                (Text("cvn"), Text("stock"), shown.EepromMissing ? "" : Text("eepromKey").Trim(), Text("extraInfo")),
                (shown.Cvn, shown.Stock, shown.EepromKey, shown.ExtraInfo.ReplaceLineEndings("\n")));
            Assert.Equal(Text("eepromKey") != "" && Text("pn") == "?", shown.EepromMissing);
            Assert.Equal(Text("eepromKey").EndsWith("[Fail]") && !shown.EepromMissing, shown.EepromKeyFailed);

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

    /// <summary>A P01 config made by the user can ask for the EEPROM key to be fixed. In a file without EEPROM data there is none.</summary>
    [Fact]
    public void Key_is_not_written_when_there_is_no_eeprom_data()
    {
        using var opened = engine.OpenSynthetic("cal-p01");
        opened.Pcm.Segments.Single(s => s.Eeprom).CS1Blocks = "0-1";
        byte[] before = (byte[])opened.Pcm.buf.Clone();
        opened.Recording = true;
        Assert.False(opened.Pcm.FixCheckSums());
        Assert.Equal(before, opened.Pcm.buf);
        Assert.Contains("Eeprom data not found, nothing changed", opened.Log);
    }

    /// <summary>The same two replacements the recorder makes: the program folder and source line numbers.</summary>
    internal static List<string> NormaliseLog(string log, string folder) => log == "" ? [] :
        // .NET Framework writes "Parameter name: x" on a line of its own, .NET 10 "(Parameter 'x')" after the message.
        Regex.Replace(log.ReplaceLineEndings("\n"), @" \(Parameter '(\w+)'\)(?=\n|$)", "\nParameter name: $1")
            .Replace("Check the source index, length, and the array's lower bounds.\nParameter name: sourceArray", "Check srcIndex and length, and the array's lower bounds.")
            .TrimEnd('\n').Split('\n')
            .Select(l => Regex.Replace(l, Regex.Escape(folder) + @"[\\/]?(.*)", m => "<app>/" + m.Groups[1].Value.Replace('\\', '/')))
            .Select(l => Regex.Replace(l, @"\bline \d+:", "line #:"))
            // The original's text for two matching platforms does not say what is wrong, so the new one is different on purpose.
            .Select(l => l.StartsWith("More than one platform matches this file: ") ? "Illegal characters in path." : l).ToList();

    internal static string Sha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}
