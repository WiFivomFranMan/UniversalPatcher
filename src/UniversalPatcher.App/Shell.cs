using System.Windows.Forms;
using Avalonia.Controls;
using Avalonia.Threading;

namespace UniversalPatcher.App;

/// <summary>Starts the program and opens its main windows, each of them once.</summary>
internal sealed class Shell(Func<string> findDataFolder)
{
    private readonly List<LogPiece> early = [];
    public LauncherWindow? Launcher { get; private set; }
    public MainWindow? Patcher { get; private set; }

    /// <summary>Loads the settings and opens what they and the command line ask for.</summary>
    public async Task StartAsync(IReadOnlyList<string> args)
    {
        string problem = await Task.Run(LoadSettings);
        StartRequest request = StartRequest.From(args, Upatcher.AppSettings.OpenInStartup);
        if (request.WorkingMode is { } mode)
            problem = Join(problem, StoredSettings.Change(s => s.WorkingMode = mode));
        problem = Join(problem, request.Problem);
        if (Upatcher.AppSettings.SplashShowTime is > 0 and var seconds)
            new SplashWindow(seconds).Show();
        if (request.Window == FirstWindow.Patcher)
            ShowPatcher(request.Files, problem);
        else
            ShowLauncher(problem);
    }

    private static string Join(string first, string second) => first == "" || second == "" ? first + second : first + Environment.NewLine + second;

    private string LoadSettings()
    {
        // No window shows the log yet.
        void Keep(object? sender, UPLogger.UPLogString e) => early.Add(new LogPiece(e.LogText, e.Bold));
        Helpers.uPLogger.UpLogUpdated += Keep;
        try
        {
            HostServices.DataRoot = findDataFolder();
            return Upatcher.LoadSettings();
        }
        catch (Exception ex)
        {
            Upatcher.AppSettings = new UpatcherSettings();
            return ex.Message;
        }
        finally
        {
            Helpers.uPLogger.UpLogUpdated -= Keep;
        }
    }

    public void ShowLauncher(string problem = "")
    {
        if (Launcher == null)
        {
            Launcher = new LauncherWindow { Shell = this };
            Launcher.Closed += (_, _) => Launcher = null;
            Launcher.Show();
        }
        Launcher.Activate();
        if (problem != "")
            Launcher.Tell(problem);
    }

    public void ShowPatcher(IReadOnlyList<string> files, string problem = "")
    {
        if (Patcher != null)
        {
            Patcher.Activate();
            return;
        }
        Patcher = new MainWindow { Shell = this };
        Patcher.Closed += (_, _) => Patcher = null;
        foreach (LogPiece piece in early)
            Patcher.ViewModel.Append(piece);
        early.Clear();
        Patcher.Show();
        // Finds the folder again when that failed before, and then says why.
        Patcher.Start(findDataFolder, files, problem);
    }

    /// <summary>An error nobody expected: the details go to a file, and the program goes on, as Windows Forms programs can.</summary>
    public async Task ReportAsync(Exception error)
    {
        string text = ErrorReport.Save(error);
        Window? window = new Window?[] { Patcher, Launcher }.Where(w => w != null).OrderByDescending(w => w!.IsActive).FirstOrDefault();
        if (window == null)
            await Console.Error.WriteLineAsync(text);
        else
            await ChoiceDialog.AskAsync(window, new HostQuestion { Title = "Error", Text = text, Buttons = MessageBoxButtons.OK, Icon = MessageBoxIcon.Error });
    }

    /// <summary>Errors in the windows end up here instead of closing the program.</summary>
    public void CatchErrors() => Dispatcher.UIThread.UnhandledException += (_, e) =>
    {
        e.Handled = true;
        _ = ReportAsync(e.Exception);
    };
}
