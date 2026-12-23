using System.Diagnostics;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using UniversalPatcher.App;
using Xunit;
using StartupUtil = UniversalPatcher.UpatcherSettings.StartupUtil;

namespace UniversalPatcher.Tests;

/// <summary>Starting the program: settings, command line, launcher, and errors nobody expected.</summary>
[Collection(EngineCollection.Name)]
public sealed class StartTests(EngineFixture engine) : WindowTest(engine), IDisposable
{
    private Shell? shell;

    public void Dispose()
    {
        shell?.Patcher?.Close();
        shell?.Launcher?.Close();
        File.Delete(SettingsFile);
        Dispatcher.UIThread.RunJobs();
    }

    private string Stored(string setting) => XDocument.Load(SettingsFile).Root!.Element(setting)!.Value;

    private string logWhileStarting = "";

    private async Task<Shell> StartAsync(params string[] args)
    {
        shell = new Shell(() =>
        {
            // As when the program finds a definition file that the user has changed. It says so once.
            if (logWhileStarting != "")
                Helpers.Logger(logWhileStarting);
            logWhileStarting = "";
            return Engine.DataFolder;
        });
        await shell.StartAsync(args);
        Dispatcher.UIThread.RunJobs();
        if (shell.Patcher is { } window)
            await Until(() => window.ViewModel.IsReady, "the definitions are loaded");
        return shell;
    }

    private static string Says(Shell shell) => shell.Launcher is { } launcher ? Find<TextBlock>(launcher, "ProblemText").Text ?? "" : Text(shell.Patcher!, "StatusText");

    [AvaloniaTheory]
    [Trait("Parity", "cli:none/Launcher")]
    [Trait("Parity", "cli:none/Patcher")]
    [Trait("Parity", "cli:arg0/-")]
    [Trait("Parity", "cli:arg0/tourist")]
    [Trait("Parity", "cli:arg0/basic")]
    [Trait("Parity", "cli:arg0/advanced")]
    [Trait("Parity", "cli:arg1/launcher")]
    [Trait("Parity", "cli:arg1/patcher")]
    [Trait("Parity", "setting:OpenInStartup")]
    [Trait("Parity", "engine:UniversalPatcher.Program")]
    [InlineData("", StartupUtil.Launcher, "Launcher", 1, "")]
    [InlineData("", StartupUtil.Patcher, "Patcher", 1, "Ready")]
    [InlineData("", StartupUtil.Tuner, "Launcher", 1, "The Tuner window is not part of this version yet.")]
    [InlineData("-", StartupUtil.Patcher, "Patcher", 1, "Ready")]
    [InlineData("tourist", StartupUtil.Launcher, "Launcher", 0, "")]
    [InlineData("- launcher", StartupUtil.Patcher, "Launcher", 1, "")]
    [InlineData("Basic patcher", StartupUtil.Launcher, "Patcher", 1, "Ready")]
    [InlineData("/advanced /patcher", StartupUtil.Launcher, "Patcher", 2, "Ready")]
    [InlineData("advanced logger", StartupUtil.Patcher, "Launcher", 2, "The Logger window is not part of this version yet.")]
    [InlineData("whatever", StartupUtil.Launcher, "Launcher", 1, "Unknown word on the command line: whatever.")]
    [InlineData("basic whatever", StartupUtil.Patcher, "Patcher", 1, "Unknown word on the command line: whatever.")]
    public async Task Command_line_and_setting_choose_window_and_mode(string line, StartupUtil setting, string window, int mode, string says)
    {
        new UpatcherSettings { WorkingMode = 1, OpenInStartup = setting, SplashShowTime = 0, ConfirmProgramExit = false }.Save();
        Shell started = await StartAsync(line.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(window, started.Patcher != null ? "Patcher" : "Launcher");
        Assert.True((started.Patcher == null) != (started.Launcher == null));
        Assert.Equal(mode, Upatcher.AppSettings.WorkingMode);
        Assert.Equal(mode.ToString(), Stored("WorkingMode"));
        // What the user chose to open is not changed by what is possible today.
        Assert.Equal(setting.ToString(), Stored("OpenInStartup"));
        if (started.Launcher is { } launcher)
            Assert.Equal((setting == StartupUtil.Launcher, setting == StartupUtil.Patcher), (Find<RadioButton>(launcher, "StartLauncher").IsChecked, Find<RadioButton>(launcher, "StartPatcher").IsChecked));
        Assert.StartsWith(says, Says(started));
        Assert.Equal(says == "", Says(started) == "");
    }

    [AvaloniaFact]
    public async Task Files_on_the_command_line_open_in_the_patcher()
    {
        using OpenedBin first = Engine.OpenSynthetic("e38-good"), second = Engine.OpenSynthetic("p01-p59-good");
        // The name of a file can contain one of the words.
        string named = CopyOf(first.Path, "basic patcher.bin");
        Shell started = await StartAsync(named, second.Path);
        await Until(() => Text(started.Patcher!, "FileNameText") == Path.GetFileName(second.Path) && !started.Patcher!.ViewModel.IsBusy, "the last file is open");
        Assert.Contains(LogOf(started.Patcher!), l => l.Contains("basic patcher.bin"));
        File.Delete(named);
    }

    [AvaloniaFact]
    [Trait("Parity", "format:xml/UpatcherSettings")]
    [Trait("Parity", "engine:UniversalPatcher.UpatcherSettings")]
    [Trait("Parity", "engine:UniversalPatcher.SerializableFont")]
    public async Task Damaged_settings_are_kept_and_reported()
    {
        File.WriteAllText(SettingsFile, "<UpatcherSettings><WorkingMode>2</WorkingMode>");
        Shell started = await StartAsync();
        string copy = SettingsFile + ".unreadable";
        Assert.StartsWith("Your settings could not be read, so the standard ones are used: ", Says(started));
        Assert.Contains(copy, Says(started));
        Assert.Equal("<UpatcherSettings><WorkingMode>2</WorkingMode>", File.ReadAllText(copy));
        File.Delete(copy);
        Assert.Equal(0, Upatcher.AppSettings.WorkingMode);

        // The damaged file is not in the way of new settings. They have the same line endings everywhere, and come back as they were.
        Click(started.Launcher!, Find<RadioButton>(started.Launcher!, "AdvancedMode"));
        Assert.Equal("", Says(started));
        string xml = File.ReadAllText(SettingsFile);
        Assert.Contains("\r\n", xml);
        Assert.DoesNotContain("\n", xml.Replace("\r\n", ""));
        Upatcher.AppSettings.PatcherLogFont = new SerializableFont("Courier New;11.5;Bold");
        Upatcher.AppSettings.MainWindowLocation = new System.Drawing.Point(-7, 12);
        Upatcher.AppSettings.Save();
        Assert.Equal("", Upatcher.LoadSettings());
        Assert.Equal((2, "Courier New;11.5;Bold", new System.Drawing.Point(-7, 12)),
            (Upatcher.AppSettings.WorkingMode, Upatcher.AppSettings.PatcherLogFont.ToString(), Upatcher.AppSettings.MainWindowLocation));
    }

    [AvaloniaFact]
    public async Task Missing_data_files_are_reported()
    {
        shell = new Shell(() => throw new DirectoryNotFoundException("No data files here."));
        await shell.StartAsync(["patcher.bin"]);
        await Until(() => Text(shell.Patcher!, "StatusText").StartsWith("patcher.bin cannot be opened"), "the file is refused", () => Text(shell.Patcher!, "StatusText"));
        Assert.Contains("No data files here.", LogOf(shell.Patcher!));
    }

    [AvaloniaFact]
    [Trait("Parity", "setting:SplashShowTime")]
    public async Task Picture_at_the_start_shows_as_long_as_the_setting_says()
    {
        new UpatcherSettings { SplashShowTime = 1 }.Save();
        var shown = new List<Window>();
        using var watch = Window.WindowOpenedEvent.AddClassHandler<SplashWindow>((w, _) => shown.Add(w));
        var time = Stopwatch.StartNew();
        await StartAsync();
        Window splash = Assert.Single(shown);
        Assert.True(splash.IsVisible);
        await Until(() => !splash.IsVisible, "the picture goes away");
        Assert.InRange(time.ElapsedMilliseconds, 900, 15000);

        shell!.Launcher!.Close();
        new UpatcherSettings { SplashShowTime = 0 }.Save();
        await StartAsync();
        Assert.Single(shown);
    }

    // ---------------------------------------------------------------- launcher

    [AvaloniaFact]
    [Trait("Parity", "action:FrmMain.this.Load")]
    [Trait("Parity", "action:FrmMain.radioTourist.CheckedChanged")]
    [Trait("Parity", "action:FrmMain.radioBasic.CheckedChanged")]
    [Trait("Parity", "action:FrmMain.radioAdvanced.CheckedChanged")]
    [Trait("Parity", "action:FrmMain.radioLauncher.CheckedChanged")]
    [Trait("Parity", "action:FrmMain.radioPatcher.CheckedChanged")]
    [Trait("Parity", "method:FrmMain.setWorkingMode()")]
    [Trait("Parity", "method:FrmMain.ctor()")]
    public async Task Launcher_shows_and_stores_mode_and_first_window()
    {
        new UpatcherSettings { WorkingMode = 1, OpenInStartup = StartupUtil.Launcher, SplashShowTime = 0 }.Save();
        LauncherWindow launcher = (await StartAsync()).Launcher!;
        string Chosen(params string[] names) => string.Join(" ", names.Where(n => Find<RadioButton>(launcher, n).IsChecked == true));
        string Modes() => Chosen("TouristMode", "BasicMode", "AdvancedMode");
        string Starts() => Chosen("StartLauncher", "StartPatcher");
        Assert.Equal(("BasicMode", "StartLauncher"), (Modes(), Starts()));
        foreach (var (name, mode) in new[] { ("TouristMode", "0"), ("AdvancedMode", "2"), ("BasicMode", "1") })
        {
            Click(launcher, Find<RadioButton>(launcher, name));
            Assert.Equal((name, mode), (Modes(), Stored("WorkingMode")));
        }
        Click(launcher, Find<RadioButton>(launcher, "StartPatcher"));
        Assert.Equal(("StartPatcher", "Patcher"), (Starts(), Stored("OpenInStartup")));
        // The original ticks "Logger" here when the window is opened again.
        launcher.Close();
        shell!.ShowLauncher();
        launcher = shell.Launcher!;
        Assert.Equal(("BasicMode", "StartPatcher"), (Modes(), Starts()));
        Click(launcher, Find<RadioButton>(launcher, "StartLauncher"));
        Assert.Equal(("StartLauncher", "Launcher"), (Starts(), Stored("OpenInStartup")));
        Assert.Equal("Very limited functionality, only basic open and save are available", ToolTip.GetTip(Find<RadioButton>(launcher, "TouristMode")));
        Screenshot(launcher, "launcher");
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmMain.btnPatcher.Click")]
    [Trait("Parity", "action:FrmMain.btnAbout.Click")]
    [Trait("Parity", "method:FrmMain.btnSettings_Click(object,EventArgs)")]
    [Trait("Parity", "action:FrmPatcher.launcherToolStripMenuItem.Click")]
    public async Task Launcher_opens_the_other_windows()
    {
        new UpatcherSettings { WorkingMode = 0, SplashShowTime = 0, ConfirmProgramExit = false }.Save();
        LauncherWindow launcher = (await StartAsync()).Launcher!;
        Click(launcher, Find<Button>(launcher, "PatcherButton"));
        MainWindow patcher = shell!.Patcher!;
        await Until(() => Text(patcher, "StatusText") == "Ready", "the definitions are loaded");
        // The same one again, and a mode chosen in one window counts in the other.
        Click(launcher, Find<Button>(launcher, "PatcherButton"));
        Assert.Same(patcher, shell.Patcher);
        Assert.False(Find<Button>(patcher, "FixButton").IsVisible);
        Click(launcher, Find<RadioButton>(launcher, "BasicMode"));
        Assert.True(Find<Button>(patcher, "FixButton").IsVisible);
        ClickMode(patcher, "AdvancedItem");
        ClickMenu(patcher, "ToolsMenu", "LauncherItem");
        Assert.Same(launcher, shell.Launcher);
        Assert.True(Find<RadioButton>(launcher, "AdvancedMode").IsChecked);

        Click(launcher, Find<Button>(launcher, "AboutButton"));
        await Until(() => launcher.OwnedWindows.Count == 1, "a window opens");
        Assert.IsType<AboutWindow>(launcher.OwnedWindows[0]).Close();
        Click(launcher, Find<Button>(launcher, "SettingsButton"));
        await Until(() => launcher.OwnedWindows.Count == 1, "a window opens");
        var settings = Assert.IsType<MoreSettingsWindow>(launcher.OwnedWindows[0]);
        Find<CheckBox>(settings, "ConfirmExitBox").IsChecked = true;
        Click(settings, Find<Button>(settings, "OkButton"));
        await Until(() => launcher.OwnedWindows.Count == 0, "the settings close");
        Assert.Equal("true", Stored("ConfirmProgramExit"));
        Upatcher.AppSettings.ConfirmProgramExit = false;

        // A closed window can be opened again.
        patcher.Close();
        Click(launcher, Find<Button>(launcher, "PatcherButton"));
        Assert.True(shell.Patcher is { IsVisible: true } next && next != patcher);
        patcher = shell.Patcher!;
        await Until(() => Text(patcher, "StatusText") == "Ready", "the definitions are loaded");

        // Closing the launcher leaves the other window open, and it can come back from there.
        launcher.Close();
        Assert.True(patcher.IsVisible);
        ClickMenu(patcher, "ToolsMenu", "LauncherItem");
        Assert.True(shell.Launcher is { IsVisible: true } again && again != launcher);
    }

    [AvaloniaFact]
    public async Task What_was_logged_before_there_was_a_window_is_in_its_log()
    {
        new UpatcherSettings { OpenInStartup = StartupUtil.Patcher, SplashShowTime = 0, ConfirmProgramExit = false }.Save();
        logWhileStarting = "Not updated: XML/changed.xml";
        Assert.Single(LogOf((await StartAsync()).Patcher!), "Not updated: XML/changed.xml");
    }

    // ---------------------------------------------------------------- old files in the XML folder

    [AvaloniaTheory]
    [Trait("Parity", "setting:XmlRootCleanup")]
    [InlineData(0, "Yes", false, 0)]
    [InlineData(0, "No", true, 0)]
    [InlineData(0, "Cancel", true, 2)]
    [InlineData(1, "", false, 1)]
    [InlineData(2, "", true, 2)]
    public async Task Old_files_in_the_XML_folder_are_moved_away_when_the_user_wants_that(int setting, string answer, bool stays, int next)
    {
        string xml = Path.Combine(Engine.DataFolder, "XML"), sub = Directory.GetFiles(Path.Combine(xml, "Common"), "*.xml").First();
        string old = Path.Combine(xml, Path.GetFileName(sub)), obsolete = Path.Combine(xml, "_obsolete");
        File.Copy(sub, old);
        try
        {
            Upatcher.AppSettings.XmlRootCleanup = setting;
            var window = new MainWindow();
            window.Show();
            Task loading = window.ViewModel.InitializeAsync(() => Engine.DataFolder);
            if (answer != "")
                Assert.Contains(Path.GetFileName(old), await Answer(window, answer));
            await loading;
            Assert.Equal("Ready", Text(window, "StatusText"));
            Assert.Equal(stays, File.Exists(old));
            Assert.Equal(!stays, Directory.Exists(obsolete) && Directory.GetFiles(obsolete, Path.GetFileName(old), SearchOption.AllDirectories).Length == 1);
            Assert.Equal(next, Upatcher.AppSettings.XmlRootCleanup);
            if (next != setting)
                Assert.Equal(next.ToString(), Stored("XmlRootCleanup"));
            window.Close();
        }
        finally
        {
            File.Delete(old);
            if (Directory.Exists(obsolete))
                Directory.Delete(obsolete, true);
            XmlPaths.Rebuild();
        }
    }

    [Fact]
    [Trait("Parity", "engine:UniversalPatcher.Serializer")]
    public void Objects_are_written_as_xml()
    {
        XElement xml = XDocument.Parse(new SerializableFont("Courier New;11.5;Bold").SerializeObject()).Root!;
        Assert.Equal(("SerializableFont", "Courier New", "11.5", "Bold"), (xml.Name.LocalName, xml.Element("FontFamily")!.Value, xml.Element("Size")!.Value, xml.Element("Style")!.Value));
    }

    // ---------------------------------------------------------------- unexpected errors

    [AvaloniaFact]
    [Trait("Parity", "event:Program.AppDomain.CurrentDomain.UnhandledException>CurrentDomain_UnhandledException")]
    [Trait("Parity", "event:Program.currentDomain.UnhandledException>MyHandler")]
    [Trait("Parity", "engine:UniversalPatcher.Program")]
    public async Task Unexpected_errors_are_shown_and_kept()
    {
        await StartAsync();
        File.Delete(ErrorReport.FileName);
        Exception error;
        try { throw new InvalidOperationException("Broken on purpose."); }
        catch (InvalidOperationException ex) { error = ex; }
        Task shown = shell!.ReportAsync(error);
        string text = await Answer(shell.Launcher!, "OK");
        await shown;
        Assert.Contains("Something went wrong: Broken on purpose.", text);
        Assert.Contains(ErrorReport.FileName, text);
        string kept = File.ReadAllText(ErrorReport.FileName);
        Assert.Contains("Broken on purpose.", kept);
        Assert.Contains(nameof(Unexpected_errors_are_shown_and_kept), kept);
        // A second one is added.
        ErrorReport.Save(new IOException("Another one."));
        Assert.StartsWith(kept, File.ReadAllText(ErrorReport.FileName));
        File.Delete(ErrorReport.FileName);

        // The program itself hands over its errors in the same way, and the window stays usable.
        var ui = Dispatcher.UIThread;
        shell.CatchErrors();
        ui.Post(() => throw new InvalidOperationException("From a button."));
        ui.RunJobs();
        Assert.Contains("From a button.", await Answer(shell.Launcher!, "OK"));
        File.Delete(ErrorReport.FileName);
    }
}
