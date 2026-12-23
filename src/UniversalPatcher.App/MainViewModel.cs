using System.Windows.Forms;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UniversalPatcher.App;

/// <summary>Runs the engine off the UI thread and holds what the window shows.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly Action<Action> onUiThread;
    /// <summary>One engine job at a time: the engine keeps its state in static fields.</summary>
    private readonly SemaphoreSlim engine = new(1, 1);

    // The state behind the window. It belongs to the running job, which changes it on a worker thread. The window gets it afterwards.
    private PcmFile? file;
    private BinReport? fileReport;
    private bool fileModified;
    private bool autodetect = true;
    /// <summary>The segment config to read files with while autodetect is off.</summary>
    private string config = "";
    private volatile bool quiet;
    private volatile bool stopping;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOpen), nameof(CanSave), nameof(CanFix))] private bool isReady;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOpen), nameof(CanSave), nameof(CanFix))] private bool isBusy;
    /// <summary>The open file was changed here and not saved yet.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Title))] private bool isModified;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotRecognisedText))] private bool autodetectConfig = true;
    [ObservableProperty] private bool showRange = true;
    [ObservableProperty] private bool showSize = true;
    [ObservableProperty] private bool showChecksum1 = true;
    [ObservableProperty] private bool showChecksum2 = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Rows))] private bool showExtraInfo = true;
    [ObservableProperty] private string status = "Loading definitions…";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFile), nameof(HasSegments), nameof(NotRecognised), nameof(NotRecognisedText), nameof(Title),
        nameof(Summary), nameof(ChecksumSummary), nameof(ChecksumsFailed), nameof(ChecksumsOk), nameof(MissingText), nameof(Rows), nameof(CanSave), nameof(CanFix))]
    private BinReport? report;

    public MainViewModel(Action<Action> onUiThread)
    {
        this.onUiThread = onUiThread;
        Helpers.uPLogger.UpLogUpdated += OnEngineLog;
    }

    public void Dispose() => Helpers.uPLogger.UpLogUpdated -= OnEngineLog;

    public bool CanOpen => IsReady && !IsBusy;
    public bool CanSave => CanOpen && HasFile;
    public bool CanFix => CanOpen && HasSegments;
    public bool HasFile => Report != null;
    public bool HasSegments => Report?.Segments.Count > 0;
    public bool NotRecognised => Report is { Recognised: false };
    public string NotRecognisedText => !AutodetectConfig
        ? $"No segments could be read with the chosen config, {Path.GetFileName(config)}. The log below has the reason."
        : Report is { PlatformFailed: true }
        ? "This file looks like a known type, but its segments could not be listed. The log below has the reason."
        : "This file does not match any platform Universal Patcher knows, so its segments cannot be listed.";
    public string Title => Report == null ? "Universal Patcher" : Report.FileName + (IsModified ? "*" : "") + " - Universal Patcher";
    public IReadOnlyList<SegmentRow> Rows => Report?.Segments.Select(s => new SegmentRow(s, ShowExtraInfo)).ToList() ?? [];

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

    // ---------------------------------------------------------------- jobs

    /// <summary>Runs one job on a worker thread, after the ones before it. Its result is the new status.</summary>
    private async Task RunAsync(string progress, Func<string> job)
    {
        await engine.WaitAsync();
        try
        {
            IsBusy = true;
            Status = progress;
            string result = "", problem = "";
            try { result = await Task.Run(job); }
            catch (Exception ex) { problem = ex.Message; }
            (Report, IsModified, AutodetectConfig, IsBusy) = (fileReport, fileModified, autodetect, false);
            if (problem == "")
                Status = result;
            else
                Tell(problem);
        }
        finally
        {
            engine.Release();
        }
    }

    public Task OpenAsync(string path)
    {
        string name = Path.GetFileName(path);
        return RunAsync("Reading " + name + "…", () =>
        {
            if (!IsReady)
                throw new InvalidOperationException(name + " cannot be opened, because the definitions could not be loaded.");
            return KeepChanges(out string why) ? Open(path) : why + name + " was not opened.";
        });
    }

    /// <summary>Asks for a file and opens it.</summary>
    public Task PickAndOpenAsync()
    {
        string before = Status;
        return RunAsync("Choose a file to open…", () =>
        {
            string path = Helpers.SelectFile("Select BIN file", Helpers.BinFilter);
            return path == "" ? before : KeepChanges(out string why) ? Open(path) : why + Path.GetFileName(path) + " was not opened.";
        });
    }

    private string Open(string path)
    {
        string name = Path.GetFileName(path);
        // PcmFile reports its own errors to the log and leaves the buffer empty when it cannot read the file.
        var opened = new PcmFile(path, autodetect, config);
        // A .phz file can hold several controllers, and the user may have closed the question which one to open.
        if (opened.buf == null && opened.Phz != null && opened.PhzControllerId < 0)
            return name + " was not opened: no controller was chosen.";
        // Nothing of the previous file may stay on screen when this fails, as if it were about this one.
        (file, fileReport, fileModified) = (null, null, false);
        if (opened.buf == null)
            return "Could not open " + name + ". The log has the reason.";
        BinReport report = ReportOf(opened);
        (file, fileReport) = (opened, report);
        FileInfoText.LogFile(file, InfoOptions);
        return report.Recognised ? $"{report.Segments.Count} segments" : !autodetect ? "No segments could be read with this config"
            : report.PlatformFailed ? "The segments could not be listed" : "Not a known file type";
    }

    /// <summary>Reading some values logs a remark each time. The log already has those from the file info text.</summary>
    private BinReport ReportOf(PcmFile pcm)
    {
        quiet = true;
        try { return BinReport.Create(pcm); }
        finally { quiet = false; }
    }

    private FileInfoOptions InfoOptions => new() { Range = ShowRange, Size = ShowSize, Checksum1 = ShowChecksum1, Checksum2 = ShowChecksum2, ExtraInfo = ShowExtraInfo };

    private PcmFile Current => file ?? throw new InvalidOperationException("No file is open.");

    // ---------------------------------------------------------------- checksums and saving

    /// <summary>Corrects the checksums of the open file in memory. Nothing is written until it is saved.</summary>
    public Task FixAsync() => RunAsync("Fixing checksums…", () =>
    {
        byte[] before = (byte[])Current.buf.Clone();
        Current.FixCheckSums();
        bool changed = !before.AsSpan().SequenceEqual(Current.buf);
        fileModified |= changed;
        fileReport = ReportOf(Current);
        string problems = Problems(fileReport);
        return (changed ? "Checksums fixed. Save the file to keep them." : problems == "" ? "All checksums were already right." : "Nothing was changed.") + problems;
    });

    /// <summary>What is still wrong after the checksums were fixed.</summary>
    private static string Problems(BinReport report)
    {
        int With(ChecksumState state) => report.Segments.Count(s => s.Checksum1.State == state || s.Checksum2.State == state);
        var problems = new List<string>();
        if (With(ChecksumState.Fail) is > 0 and var wrong)
            problems.Add($"{wrong} still do not match");
        if (With(ChecksumState.Unreadable) is > 0 and var unknown)
            problems.Add($"{unknown} could not be calculated and were left alone");
        if (report.Segments.Any(s => s.EepromKeyFailed))
            problems.Add("the EEPROM key is still wrong, this does not fix it");
        return problems.Count == 0 ? "" : " But " + string.Join(", ", problems) + ".";
    }

    public Task SaveAsync() => RunAsync("Saving…", () => Save(Current.FileName).Status);

    public Task SaveAsAsync()
    {
        string before = Status;
        return RunAsync("Choose where to save…", () =>
        {
            string target = Helpers.SelectSaveFile(Helpers.BinFilter, Current.FileName);
            return target == "" ? before : Save(target).Status;
        });
    }

    private (bool Done, string Status) Save(string target)
    {
        string name = Path.GetFileName(target);
        bool warned = false;
        void Watch(object? sender, UPLogger.UPLogString e) => warned |= e.LogText.StartsWith("Note: ") || e.LogText.StartsWith("Warning:");
        Helpers.uPLogger.UpLogUpdated += Watch;
        bool saved;
        try
        {
            Helpers.Logger("Saving to file: " + target);
            saved = BinFile.Save(Current, target);
            if (saved)
                Helpers.Logger("Done.");
        }
        finally
        {
            Helpers.uPLogger.UpLogUpdated -= Watch;
        }
        // Saving can fix checksums, also when writing the file fails afterwards.
        fileModified = !saved && (fileModified || BinFile.IsModified(Current));
        fileReport = ReportOf(Current);
        return (saved, !saved ? "Could not save " + name + ". The log has the reason."
            : "Saved " + name + (warned ? ". The log has a warning about this file." : "."));
    }

    /// <summary>Whether checksums are fixed automatically when a file is saved. The original has this among its settings.</summary>
    public bool FixWhenSaving
    {
        get => IsReady && !Upatcher.AppSettings.DisableAutoFixChecksum;
        set
        {
            if (!IsReady || value == FixWhenSaving)
                return;
            Upatcher.AppSettings.DisableAutoFixChecksum = !value;
            try
            {
                Upatcher.AppSettings.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Tell("This choice only counts until the program closes, because it could not be stored: " + ex.Message);
            }
            OnPropertyChanged();
        }
    }
    partial void OnIsReadyChanged(bool value) => OnPropertyChanged(nameof(FixWhenSaving));

    // ---------------------------------------------------------------- unsaved changes

    /// <summary>Whether the window cannot close right away.</summary>
    public bool MustAskBeforeClosing => IsBusy || IsModified || FileIsGone;
    private bool FileIsGone => file != null && !File.Exists(file.FileName);

    /// <summary>Lets the running job end and asks about unsaved changes.</summary>
    /// <returns>False when the window has to stay open.</returns>
    public async Task<bool> MayCloseAsync()
    {
        bool may = false;
        stopping = true;
        string before = Status;
        await RunAsync("Closing…", () =>
        {
            stopping = false;
            may = KeepChanges(out string why);
            return may || why == "" ? before : why;
        });
        return may;
    }

    /// <summary>Asks whether to save the open file, if that is needed, and does it.</summary>
    /// <param name="why">Set when saving failed.</param>
    /// <returns>False when the user cancelled or saving failed, so the file has to stay open.</returns>
    private bool KeepChanges(out string why)
    {
        why = "";
        if (file == null || !fileModified && !FileIsGone)
            return true;
        string name = Path.GetFileName(file.FileName);
        DialogResult answer = HostServices.Ask(new HostQuestion
        {
            Title = "Save changes?",
            Text = FileIsGone ? name + " is no longer in its folder. Save it there again?" : name + " has changes that are not saved. Save them now?",
            Buttons = MessageBoxButtons.YesNoCancel,
            Icon = MessageBoxIcon.Question
        });
        if (answer != DialogResult.Yes)
            return answer == DialogResult.No;
        (bool saved, string status) = Save(file.FileName);
        if (!saved)
            why = status + " ";
        return saved;
    }

    // ---------------------------------------------------------------- segment config

    /// <summary>Switching autodetect off asks for a segment config. The open file is read again with the new choice.</summary>
    /// <remarks>The original keeps the addresses found with the old config, so its list then mixes both.</remarks>
    public Task SetAutodetectAsync(bool on)
    {
        string before = Status;
        return RunAsync("Choosing the segment config…", () =>
        {
            if (on == autodetect)
                return before;
            string chosen = "";
            if (!on)
            {
                string last = file?.configFileFullName is { Length: > 0 } used ? used : XmlPaths.Root + Path.DirectorySeparatorChar;
                chosen = Helpers.SelectFile("Select XML file", Helpers.SegmentConfigFilter, last);
                if (chosen == "")
                    return before;
            }
            if (!KeepChanges(out string why))
                return why + "The segment config was not changed.";
            (autodetect, config) = (on, chosen);
            string next = on ? "The type of a file is detected again." : "Files are now read with " + Path.GetFileName(config) + ".";
            return file == null ? next : next + " " + Path.GetFileName(file.FileName) + ": " + Open(file.FileName);
        });
    }

    // ---------------------------------------------------------------- several files

    /// <summary>Writes the information about the open file to the log again, with the current choices.</summary>
    public Task InfoToLogAsync() => RunAsync("Writing file info…", () =>
    {
        FileInfoText.LogSegments(Current, InfoOptions);
        return "The file info is in the log.";
    });

    public Task InfoOfFilesToLogAsync(IReadOnlyList<string> paths) => RunAsync("Reading files…", () =>
    {
        int read = 0;
        int done = ForEach(paths, path =>
        {
            var pcm = new PcmFile(path, autodetect, config);
            if (pcm.buf == null)
                return;
            FileInfoText.LogFile(pcm, InfoOptions);
            read++;
        });
        Helpers.Logger("[Done]");
        return $"The info of {Files(read)} is in the log.{Stopped(done, paths.Count)}{(read < done ? $" {done - read} could not be read." : "")}";
    });

    /// <summary>Fixes the checksums inside the files themselves.</summary>
    public Task FixFilesAsync(IReadOnlyList<string> paths) => RunAsync("Fixing checksums…", () =>
    {
        int corrected = 0, right = 0, unknown = 0, incomplete = 0;
        int done = ForEach(paths, path =>
        {
            // Always detected: with autodetect off, the original has no config here and does nothing at all.
            var pcm = new PcmFile(path, true, "");
            if (pcm.buf == null)
                return;
            if (pcm.Segments.Count == 0)
            {
                unknown++;
                return;
            }
            byte[] before = (byte[])pcm.buf.Clone();
            pcm.FixCheckSums();
            bool changed = !before.AsSpan().SequenceEqual(pcm.buf);
            if (changed)
            {
                Helpers.Logger("Saving file: " + path);
                if (!BinFile.Save(pcm, path))
                    return;
                Helpers.Logger("[OK]");
            }
            if (Problems(ReportOf(pcm)) != "")
                incomplete++;
            else if (changed)
                corrected++;
            else
                right++;
        });
        Helpers.Logger("[Checksums fixed]");
        int failed = done - corrected - right - unknown - incomplete;
        // The open file shows what is in it now, unless it has other changes that are not saved.
        string open = file?.FileName ?? "";
        if (paths.Take(done).Contains(open, StringComparer.OrdinalIgnoreCase) && !fileModified)
            Open(open);
        var parts = new List<string> { $"Fixed {Files(corrected)}" };
        void Add(int count, string text)
        {
            if (count > 0)
                parts.Add($"{count} {text}");
        }
        Add(right, "already right");
        Add(incomplete, "not completely fixed");
        Add(unknown, "of an unknown type");
        Add(failed, "failed");
        string summary = string.Join(", ", parts) + "." + Stopped(done, paths.Count);
        Helpers.Logger(summary);
        return summary + (incomplete + unknown + failed > 0 ? " The log has the details." : "");
    });

    private static string Files(int count) => count == 1 ? "1 file" : count + " files";
    private static string Stopped(int done, int count) => done < count ? $" Stopped after {done} of {count}." : "";

    /// <returns>How many files were done: fewer than all when the window is being closed.</returns>
    private int ForEach(IReadOnlyList<string> paths, Action<string> action)
    {
        for (int i = 0; i < paths.Count; i++)
        {
            if (stopping)
                return i;
            string progress = $"File {i + 1} of {paths.Count}: {Path.GetFileName(paths[i])}";
            onUiThread(() =>
            {
                // This can arrive after the job has ended.
                if (IsBusy)
                    Status = progress;
            });
            try
            {
                action(paths[i]);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Helpers.LoggerBold(Path.GetFileName(paths[i]) + ": " + ex.Message);
            }
        }
        return paths.Count;
    }

    // ---------------------------------------------------------------- log

    private readonly List<LogPiece> pending = [];

    /// <summary>New log text, several pieces at once. Raised on the UI thread.</summary>
    public event Action<IReadOnlyList<LogPiece>>? Logged;

    private void OnEngineLog(object? sender, UPLogger.UPLogString e)
    {
        if (!quiet)
            Append(new LogPiece(e.LogText, e.Bold));
    }

    /// <summary>Tells the user something in the status line, and keeps it in the log.</summary>
    public void Tell(string message)
    {
        Status = message;
        Append(new LogPiece(message + Environment.NewLine, true, true));
    }

    private void Append(LogPiece piece)
    {
        lock (pending)
        {
            pending.Add(piece);
            if (pending.Count > 1)
                return;     // The UI thread has been asked already.
        }
        onUiThread(() =>
        {
            LogPiece[] pieces;
            lock (pending)
            {
                pieces = [.. pending];
                pending.Clear();
            }
            Logged?.Invoke(pieces);
        });
    }
}

/// <summary>A segment formatted for the grid.</summary>
public sealed class SegmentRow(SegmentReport segment, bool extraInfo = true)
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
    public ChecksumCell Checksum1 { get; } = segment.EepromMissing ? new("(no EEPROM data)", false, false) : segment.EepromKey == "" ? new(segment.Checksum1)
        : segment.EepromKeyFailed ? new("Key wrong", false, true) : new("Key OK", true, false);
    public ChecksumCell Checksum2 { get; } = new(segment.Checksum2);
    public string Notes => string.Join("   ", new[]
    {
        segment.EepromKey,
        segment.Hidden || !extraInfo ? "" : string.Join("   ", segment.ExtraInfo.ReplaceLineEndings("\n").Split('\n').Select(s => s.Trim())),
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
