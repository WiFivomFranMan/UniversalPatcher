using CommunityToolkit.Mvvm.ComponentModel;

namespace UniversalPatcher.App;

// The segments of all files that were read, the ones with a wrong checksum, and the search for bytes.
public sealed partial class MainViewModel
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AllSegmentsTitle))] private IReadOnlyList<StaticSegmentInfo> allSegments = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BadSegmentsTitle))] private IReadOnlyList<StaticSegmentInfo> badSegments = [];
    /// <summary>The original does not store this one.</summary>
    [ObservableProperty] private bool autoRefreshBad = true;

    public string AllSegmentsTitle => AllSegments.Count == 0 ? "File info" : $"File info ({AllSegments.Count})";
    public string BadSegmentsTitle => BadSegments.Count == 0 ? "Bad checksums" : $"Bad checksums ({BadSegments.Count})";

    public bool AutoRefresh
    {
        get => Settings.AutorefreshFileinfo;
        set
        {
            if (value != AutoRefresh)
                Change(s => s.AutorefreshFileinfo = value);
        }
    }

    // The engine adds to its lists while it reads files, so the window shows copies. Only call these between jobs.
    public void RefreshSegments() => AllSegments = [.. Upatcher.SegmentList ?? []];
    public void RefreshBadSegments() => BadSegments = [.. Upatcher.BadChkFileList ?? []];

    public void ClearSegments()
    {
        Upatcher.SegmentList = [];
        RefreshSegments();
    }

    public void ClearBadSegments()
    {
        Upatcher.BadChkFileList = [];
        RefreshBadSegments();
    }

    private void RefreshLists()
    {
        if (AutoRefresh && AllSegments.Count != Upatcher.SegmentList?.Count)
            RefreshSegments();
        if (AutoRefreshBad && BadSegments.Count != Upatcher.BadChkFileList?.Count)
            RefreshBadSegments();
    }

    /// <summary>Asks for a name and writes one of the lists as a .csv file.</summary>
    public Task SaveListAsync(bool bad, bool asDecimal)
    {
        string before = Status;
        var segments = bad ? BadSegments : AllSegments;
        return RunAsync("Choose where to save…", () =>
        {
            string target = Helpers.SelectSaveFile(Helpers.CsvFilter);
            if (target == "")
                return before;
            Helpers.Logger("Writing to file: " + Path.GetFileName(target), false);
            SegmentListCsv.Write(target, segments, asDecimal);
            Helpers.Logger(" [OK]");
            return "Saved " + Path.GetFileName(target) + ".";
        });
    }

    // ---------------------------------------------------------------- search for bytes

    private readonly ByteSearch search = new();
    private volatile bool stopSearch;
    [ObservableProperty] private string searchBytes = "";
    [ObservableProperty] private string searchStart = "0";
    [ObservableProperty] private bool isSearching;

    public Task SearchAsync() => RunAsync("Searching…", () => Found(search.Find(Current, SearchBytes, SearchStart)));
    public Task SearchNextAsync() => RunAsync("Searching…", () => Found(search.FindNext(Current, SearchBytes, SearchStart)));
    private static string Found(uint? address) => address is { } a ? $"Found at address {a:X}." : "Not found.";

    public async Task SearchAllAsync()
    {
        stopSearch = false;
        IsSearching = true;
        await RunAsync("Searching…", () =>
        {
            int found = search.FindAll(Current, SearchBytes, SearchStart, () => stopSearch || stopping, out bool stopped);
            return (stopped ? "Stopped. " : "") + (found == 1 ? "Found once." : $"Found {found} times.");
        });
        IsSearching = false;
    }

    public void StopSearch() => stopSearch = true;
}
