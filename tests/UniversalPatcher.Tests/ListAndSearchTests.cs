using System.Globalization;
using System.Text;
using System.Text.Json;
using UniversalPatcher.Testing;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>The segment lists as .csv files and the search for bytes, compared with what the original's window wrote.</summary>
[Collection(EngineCollection.Name)]
public sealed class ListAndSearchTests(EngineFixture engine) : IDisposable
{
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;
    private readonly string file = Path.Combine(Path.GetTempPath(), "up-list-" + Guid.NewGuid().ToString("N") + ".csv");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = culture;
        File.Delete(file);
    }

    public static IEnumerable<TheoryDataRow<string>> CaseNames => SegmentTests.CaseNames;

    private static string Hash(IReadOnlyCollection<string> lines) => $"{lines.Count} lines {SegmentTests.Sha256(Encoding.UTF8.GetBytes(string.Join("\n", lines)))}";

    [Theory]
    [MemberData(nameof(CaseNames))]
    [Trait("Parity", "action:FrmPatcher.btnSaveCSV.Click")]
    [Trait("Parity", "action:FrmPatcher.btnSaveDecCsv.Click")]
    [Trait("Parity", "action:FrmPatcher.btnCustomSearch.Click")]
    [Trait("Parity", "action:FrmPatcher.btnCustomSearchNext.Click")]
    [Trait("Parity", "action:FrmPatcher.btnCustomFindAll.Click")]
    [Trait("Parity", "method:FrmPatcher.ShowCustomSearchResult(uint)")]
    [Trait("Parity", "format:ext/csv")]
    public void Lists_and_searches_match_the_original(string name)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using OpenedBin opened = engine.OpenSynthetic(name);
        if (!SegmentTests.Recorded(name).TryGetProperty("window", out JsonElement original))
        {
            Assert.True(opened.Pcm.buf == null || opened.Pcm.buf.Length == 0);
            return;
        }
        List<StaticSegmentInfo> segments = [.. Upatcher.SegmentList];
        Assert.Equal(original.GetProperty("segments").GetInt32(), segments.Count);
        foreach (var (button, asDecimal) in new[] { ("btnSaveCSV", false), ("btnSaveDecCsv", true) })
        {
            SegmentListCsv.Write(file, segments, asDecimal);
            string text = File.ReadAllText(file);
            Assert.EndsWith("\r\n", text);
            string[] lines = text[..^2].Split("\r\n");
            Assert.Equal(segments.Count + 1, lines.Length);
            Assert.DoesNotContain(lines, l => l.Contains('\n'));
            // The original leaves out the last segment. The titles are missing too when it has no list yet.
            string recorded = original.GetProperty(button).GetString()!;
            List<string> written = segments.Count > 0 ? SegmentTests.NormaliseLog(string.Join("\n", lines[..^1]), engine.DataFolder) : recorded == Hash([""]) ? [""] : [.. lines];
            Assert.True(recorded == Hash(written), button + " writes something else than the original:\n" + string.Join("\n", written));
        }

        int start = opened.Log.Length;
        opened.Recording = true;
        var search = new ByteSearch();
        foreach (WindowSearches.Search s in WindowSearches.For(opened.Pcm.buf))
            _ = s.Button switch
            {
                "Search" => search.Find(opened.Pcm, s.Bytes, s.Start),
                "SearchNext" => search.FindNext(opened.Pcm, s.Bytes, s.Start),
                _ => (uint?)search.FindAll(opened.Pcm, s.Bytes, s.Start, () => false, out bool _)
            };
        List<string> found = SegmentTests.NormaliseLog(opened.Log[start..], engine.DataFolder);
        Assert.True(original.GetProperty("search").GetString() == Hash(found), "The search logs something else than the original:\n" + string.Join("\n", found));
    }
}
