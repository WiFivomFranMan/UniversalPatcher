using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UniversalPatcher.App;

// The log and the debug text: on screen and in files.
public sealed partial class MainViewModel
{
    private readonly List<LogPiece> pending = [];
    private readonly StringBuilder debugText = new();
    private RtfLogFile? logFile;
    private DebugListener? debugListener;
    private DebugLogFile? debugFile;

    /// <summary>New log text, several pieces at once. Raised on the UI thread.</summary>
    public event Action<IReadOnlyList<LogPiece>>? Logged;

    [ObservableProperty] private bool logToDisplay = true;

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

    internal void Append(LogPiece piece)
    {
        try
        {
            logFile?.Write(piece.Text, piece.Bold, piece.StartsLine);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The text itself still goes to the screen.
            onUiThread(() => StopLogFile("The log file could not be written any more: " + ex.Message));
        }
        if (!LogToDisplay)
            return;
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

    // ---------------------------------------------------------------- log file

    /// <summary>Writes everything that is logged to a new file in the Log folder.</summary>
    public bool LogToFile
    {
        get => logFile != null;
        set
        {
            if (value == LogToFile)
                return;
            if (!value)
                StopLogFile("Logfile closed");
            else
                try
                {
                    logFile = RtfLogFile.Create();
                    Append(new LogPiece("Logging to file: " + logFile.FileName + Environment.NewLine, false, true));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Tell("The log file could not be created: " + ex.Message);
                }
            OnPropertyChanged();
        }
    }

    private void StopLogFile(string message)
    {
        if (logFile == null)
            return;
        RtfLogFile closing = logFile;
        logFile = null;
        try
        {
            closing.Dispose();
        }
        catch (IOException ex)
        {
            message = "The log file could not be completed: " + ex.Message;
        }
        Append(new LogPiece(message + Environment.NewLine, false, true));
        OnPropertyChanged(nameof(LogToFile));
    }

    /// <summary>Asks for a name and writes the text of a log with its bold parts. A .txt file gets the plain text.</summary>
    internal Task SaveLogAsync(IReadOnlyList<LogPiece> text, SerializableFont font)
    {
        string before = Status;
        return RunAsync("Choose where to save…", () =>
        {
            string target = Helpers.SelectSaveFile(Helpers.RtfFilter);
            if (target == "")
                return before;
            File.WriteAllText(target, Path.GetExtension(target).Equals(".txt", StringComparison.OrdinalIgnoreCase)
                ? string.Concat(text.Select(p => p.Text)).ReplaceLineEndings("\r\n")
                : RtfText.Write(text.Select(p => (p.Text, p.Bold)), font.FontFamily, font.Size));
            return "Saved " + Path.GetFileName(target) + ".";
        });
    }

    // ---------------------------------------------------------------- debug text

    /// <summary>Shows what the engine reports about its work. Stored, as in the original.</summary>
    public bool DebugToScreen
    {
        get => debugListener != null;
        set
        {
            if (value == DebugToScreen)
                return;
            ListenToDebug(value);
            Change(s => s.DebugOn = value);
        }
    }

    internal void ListenToDebug(bool on)
    {
        debugListener?.Dispose();
        debugListener = !on ? null : new DebugListener(text =>
        {
            lock (debugText)
                debugText.Append(text);
        });
        OnPropertyChanged(nameof(DebugToScreen));
    }

    /// <summary>The debug text since the last call. The window asks several times a second, as there can be thousands of lines.</summary>
    internal string TakeDebugText()
    {
        lock (debugText)
        {
            string text = debugText.ToString();
            debugText.Clear();
            return text;
        }
    }

    public bool DebugToFile => debugFile != null;

    /// <summary>Asks for a file and writes the debug text to it, or closes that file.</summary>
    public Task SwitchDebugFileAsync()
    {
        string before = Status;
        return RunAsync("Choose where to save…", () =>
        {
            if (debugFile != null)
            {
                string done = debugFile.FileName;
                Helpers.Logger("Closing debug logfile: " + done);
                debugFile.Dispose();
                debugFile = null;
                return "The debug log is in " + done;
            }
            string target = Helpers.SelectSaveFile(Helpers.DebuglogFilter);
            if (target == "")
                return before;
            Helpers.Logger("Creating debug logfile: " + target);
            debugFile = new DebugLogFile(target);
            return "Writing the debug log to " + target;
        });
    }

    private void CloseLogs()
    {
        StopLogFile("Logfile closed");
        debugListener?.Dispose();
        debugFile?.Dispose();
        (debugListener, debugFile) = (null, null);
    }
}
