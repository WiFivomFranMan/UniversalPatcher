using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UniversalPatcher.App;

/// <summary>Runs the engine off the UI thread and holds what the window shows.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly Action<Action> onUiThread;
    private readonly SemaphoreSlim engine = new(1, 1);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOpen))] private bool isReady;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOpen))] private bool isBusy;
    [ObservableProperty] private string status = "Loading definitions…";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFile), nameof(HasSegments), nameof(NotRecognised), nameof(NotRecognisedText), nameof(Title),
        nameof(Summary), nameof(ChecksumSummary), nameof(ChecksumsFailed), nameof(ChecksumsOk), nameof(MissingText), nameof(Rows))]
    private BinReport? report;

    public MainViewModel(Action<Action> onUiThread)
    {
        this.onUiThread = onUiThread;
        Helpers.uPLogger.UpLogUpdated += (_, e) => onUiThread(() => Append(e.LogText, e.Bold));
    }

    public bool CanOpen => IsReady && !IsBusy;
    public ObservableCollection<LogLine> Log { get; } = [];
    public bool HasFile => Report != null;
    public bool HasSegments => Report?.Segments.Count > 0;
    public bool NotRecognised => Report is { Recognised: false };
    public string NotRecognisedText => Report is { PlatformFailed: true }
        ? "This file looks like a known type, but its segments could not be listed. The log below has the reason."
        : "This file does not match any platform Universal Patcher knows, so its segments cannot be listed.";
    public string Title => Report == null ? "Universal Patcher" : Report.FileName + " - Universal Patcher";
    public IReadOnlyList<SegmentRow> Rows => Report?.Segments.Select(s => new SegmentRow(s)).ToList() ?? [];

    public string Summary
    {
        get
        {
            if (Report == null)
                return "";
            string size = $"{Report.Size:N0} bytes";
            return Report.Recognised
                ? $"Platform {Report.Platform} (v {Report.PlatformVersion})   ·   OS {Report.OS}   ·   {size}"
                : size;
        }
    }

    private int Count(params ChecksumState[] states) =>
        Report?.Segments.Count(s => states.Contains(s.Checksum1.State) || states.Contains(s.Checksum2.State)) ?? 0;
    private int FailedCount => Count(ChecksumState.Fail);
    private int UnreadableCount => Count(ChecksumState.Unreadable);
    private bool EepromKeyFailed => Report?.Segments.Any(s => s.EepromKeyFailed) ?? false;
    public bool ChecksumsFailed => FailedCount > 0 || UnreadableCount > 0 || EepromKeyFailed;
    /// <summary>Everything the platform defines was found, read and compared.</summary>
    public bool ChecksumsOk => !ChecksumsFailed && Report?.MissingSegments.Count == 0 && Count(ChecksumState.Ok) > 0;
    public string ChecksumSummary
    {
        get
        {
            int compared = Count(ChecksumState.Ok, ChecksumState.Fail);
            string segments = compared == 1 ? "segment" : "segments";
            var parts = new List<string>();
            if (FailedCount > 0)
                parts.Add($"Checksum mismatch in {FailedCount} of {compared} checked {segments}");
            else if (compared > 0)
                parts.Add($"Checksums match in {(ChecksumsOk ? "all " : "")}{compared} checked {segments}");
            if (UnreadableCount > 0)
                parts.Add($"{UnreadableCount} could not be checked");
            if (Report?.MissingSegments.Count > 0)
                parts.Add($"{Report.MissingSegments.Count} not found in the file");
            if (EepromKeyFailed)
                parts.Add("the EEPROM key is wrong");
            string text = string.Join(", ", parts);
            return text == "" ? "" : char.ToUpperInvariant(text[0]) + text[1..];
        }
    }
    public string MissingText => Report?.MissingSegments.Count > 0
        ? "Defined for this platform but not found in the file: " + string.Join(", ", Report.MissingSegments) : "";

    /// <summary>Loads the definitions. Files opened meanwhile wait until that is done.</summary>
    public async Task InitializeAsync(Func<string> findDataFolder)
    {
        await engine.WaitAsync();
        bool loading = true;
        void Progress(string text) => onUiThread(() =>
        {
            // Queued messages can arrive after loading has ended and must not replace a newer status.
            if (loading)
                Status = "Loading definitions: " + text;
        });
        HostServices.StartupProgress += Progress;
        try
        {
            string problem = await Task.Run(() =>
            {
                HostServices.DataRoot = findDataFolder();
                return Upatcher.InitializeEngine();
            });
            loading = false;
            IsReady = true;
            Status = problem == "" ? "Ready" : "Files can be opened, but " + problem + " The log has the reason.";
        }
        catch (Exception ex)
        {
            loading = false;
            Tell(ex.Message);
        }
        finally
        {
            HostServices.StartupProgress -= Progress;
            engine.Release();
        }
    }

    public async Task OpenAsync(string path)
    {
        string name = Path.GetFileName(path);
        await engine.WaitAsync();
        try
        {
            if (!IsReady)
            {
                Tell(name + " cannot be opened, because the definitions could not be loaded.");
                return;
            }
            IsBusy = true;
            Status = "Reading " + name + "…";
            // PcmFile reports its own errors to the log and leaves the buffer empty when it cannot read the file.
            // Nothing of the previous file may stay on screen then, as if it were about this one.
            (BinReport? opened, bool cancelled) = await Task.Run(() =>
            {
                var pcm = new PcmFile(path, true, "");
                // A .phz file can hold several controllers, and the user may have closed the question which one to open.
                return pcm.buf == null ? (null, pcm.Phz != null && pcm.PhzControllerId < 0) : (BinReport.Create(pcm), false);
            });
            if (cancelled)
            {
                Status = name + " was not opened: no controller was chosen.";
                return;
            }
            Report = opened;
            Status = Report == null ? "Could not open " + name + ". The log has the reason."
                : Report.Recognised ? $"{Report.Segments.Count} segments"
                : Report.PlatformFailed ? "The segments could not be listed" : "Not a known file type";
        }
        catch (Exception ex)
        {
            Report = null;
            Tell("Could not open " + name + ": " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            engine.Release();
        }
    }

    /// <summary>Tells the user something in the status line, and keeps it in the log.</summary>
    public void Tell(string message)
    {
        Status = message;
        Append((Log.Count > 0 && Log[^1].Text != "" ? Environment.NewLine : "") + message + Environment.NewLine, true);
    }

    private void Append(string text, bool bold)
    {
        // The engine writes lines in pieces; join them until it sends the line break.
        string[] parts = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0 || Log.Count == 0)
                Log.Add(new LogLine());
            LogLine line = Log[^1];
            line.Text += parts[i];
            line.IsBold |= bold && parts[i].Length > 0;
        }
    }
}

public sealed partial class LogLine : ObservableObject
{
    [ObservableProperty] private string text = "";
    [ObservableProperty] private bool isBold;
}

/// <summary>A segment formatted for the grid.</summary>
public sealed class SegmentRow(SegmentReport segment)
{
    public string Name => segment.Name;
    // As in the original, a hidden segment only shows its checksums.
    public string PartNumber => segment.Hidden ? "" : segment.PartNumber;
    public string Version => segment.Hidden ? "" : segment.Version;
    public string SegmentNumber => segment.Hidden ? "" : segment.SegmentNumber;
    public string Address => segment.Hidden ? "" : segment.Address;
    public string Size => segment.Hidden ? "" : segment.Size;
    public string Cvn => segment.Cvn;
    public string Stock => segment.Stock.Trim('[', ']') is "n/a" ? "" : segment.Stock.Trim('[', ']');
    /// <summary>The GM EEPROM segment has a key instead of a checksum. The values are among the details.</summary>
    public ChecksumCell Checksum1 { get; } = segment.EepromKey == "" ? new(segment.Checksum1)
        : segment.EepromKeyFailed ? new("Key wrong", false, true) : new("Key OK", true, false);
    public ChecksumCell Checksum2 { get; } = new(segment.Checksum2);
    public string Notes => string.Join("   ", new[]
    {
        segment.EepromKey,
        segment.Hidden ? "" : string.Join("   ", segment.ExtraInfo.ReplaceLineEndings("\n").Split('\n').Select(s => s.Trim())),
        segment.Error == "" ? "" : "Could not be read completely: " + segment.Error
    }.Where(s => s != ""));
    public string? NotesTip => Notes == "" ? null : Notes.Replace("   ", Environment.NewLine);
}

public sealed record ChecksumCell(string Text, bool IsOk, bool IsFail)
{
    public ChecksumCell(ChecksumReport checksum) : this(checksum.State switch
    {
        ChecksumState.Ok => "OK  " + checksum.Stored,
        ChecksumState.Fail => $"{checksum.Stored}, should be {checksum.Calculated}",
        ChecksumState.NotStored => checksum.Calculated + "  (not stored)",
        ChecksumState.Unreadable => $"{checksum.Stored}  (cannot be checked)".Trim(),
        _ => ""
    }, checksum.State == ChecksumState.Ok, checksum.State is ChecksumState.Fail or ChecksumState.Unreadable)
    { }
}
