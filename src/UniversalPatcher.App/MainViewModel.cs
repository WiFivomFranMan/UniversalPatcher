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
        ? "This file's segments cannot be listed, because its platform could not be loaded. The log below has the reason."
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

    private int FailedCount => Report?.Segments.Count(s => s.Checksum1.State == ChecksumState.Fail || s.Checksum2.State == ChecksumState.Fail) ?? 0;
    private int CheckedCount => Report?.Segments.Count(s => s.Checksum1.State is ChecksumState.Ok or ChecksumState.Fail
        || s.Checksum2.State is ChecksumState.Ok or ChecksumState.Fail) ?? 0;
    public bool ChecksumsFailed => FailedCount > 0;
    public bool ChecksumsOk => CheckedCount > 0 && FailedCount == 0;
    public string ChecksumSummary => FailedCount > 0
        ? $"Checksum mismatch in {FailedCount} of {CheckedCount} checked segments"
        : CheckedCount > 0 ? $"Checksums match in all {CheckedCount} checked segments" : "";
    public string MissingText => Report?.MissingSegments.Count > 0
        ? "Defined for this platform but not found in the file: " + string.Join(", ", Report.MissingSegments) : "";

    public async Task InitializeAsync(string dataFolder)
    {
        HostServices.DataRoot = dataFolder;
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
            await Task.Run(Upatcher.InitializeEngine);
            loading = false;
            IsReady = true;
            Status = "Ready";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            loading = false;
            Status = ex.Message;
            Append(ex.Message + Environment.NewLine, true);
        }
        finally
        {
            HostServices.StartupProgress -= Progress;
        }
    }

    public async Task OpenAsync(string path)
    {
        await engine.WaitAsync();
        IsBusy = true;
        Status = "Reading " + Path.GetFileName(path) + "…";
        try
        {
            // PcmFile reports its own errors to the log and leaves the buffer empty when it cannot read the file.
            var pcm = await Task.Run(() => new PcmFile(path, true, ""));
            if (pcm.buf == null)
            {
                Status = "Could not open " + Path.GetFileName(path) + ". The log has the reason.";
                return;
            }
            Report = await Task.Run(() => BinReport.Create(pcm));
            Status = Report.Recognised ? $"{Report.Segments.Count} segments"
                : Report.PlatformFailed ? "The platform could not be loaded" : "Not a known file type";
        }
        finally
        {
            IsBusy = false;
            engine.Release();
        }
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
    public ChecksumCell Checksum1 { get; } = new(segment.Checksum1, segment.EepromKey);
    public ChecksumCell Checksum2 { get; } = new(segment.Checksum2, "");
    public string Notes => string.Join("   ", new[]
    {
        segment.Hidden ? "" : string.Join("   ", segment.ExtraInfo.ReplaceLineEndings("\n").Split('\n').Select(s => s.Trim())),
        segment.Error == "" ? "" : "Could not be read completely: " + segment.Error
    }.Where(s => s != ""));
}

public sealed class ChecksumCell(ChecksumReport checksum, string eepromKey)
{
    public bool IsOk => checksum.State == ChecksumState.Ok;
    public bool IsFail => checksum.State == ChecksumState.Fail;
    public string Text => checksum.State switch
    {
        ChecksumState.Ok => "OK  " + checksum.Stored,
        ChecksumState.Fail => $"Mismatch  {checksum.Stored}, should be {checksum.Calculated}",
        ChecksumState.NotStored => checksum.Calculated + "  (not stored)",
        _ => eepromKey
    };
}
