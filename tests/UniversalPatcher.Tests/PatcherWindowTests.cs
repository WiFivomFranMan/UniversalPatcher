using System.Diagnostics;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>The main window apart from opening, fixing and saving: modes, settings, lists of segments, search for bytes.</summary>
[Collection(EngineCollection.Name)]
public sealed class PatcherWindowTests(EngineFixture engine) : WindowTest(engine), IDisposable
{
    private readonly Func<TopLevel, Uri, Task<bool>> launch = Links.Launch;
    private readonly Func<ProcessStartInfo, Task<int>> run = FileManager.Run;
    private readonly List<string> targets = [];

    public void Dispose()
    {
        (Links.Launch, FileManager.Run) = (launch, run);
        targets.ForEach(File.Delete);
        File.Delete(SettingsFile);
    }

    private string Stored(string setting) => XDocument.Load(SettingsFile).Root!.Element(setting)!.Value;
    private string Target(string name)
    {
        string path = Path.Combine(Engine.DataFolder, name);
        targets.Add(path);
        return path;
    }

    /// <summary>Clicks a button on one of the tabs and waits until its work is done.</summary>
    private static async Task Press(MainWindow window, string button)
    {
        Click(window, Find<Button>(window, button));
        await Until(() => !window.ViewModel.IsBusy && !window.ViewModel.IsSearching, button + " is done", () => window.ViewModel.Status);
    }

    private static void Open(MainWindow window, string tab)
    {
        Click(window, Find<TabItem>(window, tab));
        Assert.Same(Find<TabItem>(window, tab), Find<TabControl>(window, "Tabs").SelectedItem);
    }

    // ---------------------------------------------------------------- modes and settings

    [AvaloniaFact]
    [Trait("Parity", "method:FrmPatcher.SetWorkingMode()")]
    [Trait("Parity", "action:FrmPatcher.touristToolStripMenuItem.Click")]
    [Trait("Parity", "action:FrmPatcher.basicToolStripMenuItem.Click")]
    [Trait("Parity", "action:FrmPatcher.advancedToolStripMenuItem.Click")]
    [Trait("Parity", "action:FrmPatcher.menuStrip1.ItemClicked")]
    [Trait("Parity", "action:FrmPatcher.this.Load")]
    [Trait("Parity", "method:FrmPatcher.ctor()")]
    [Trait("Parity", "setting:WorkingMode")]
    public async Task Each_mode_shows_more_of_the_window()
    {
        using OpenedBin opened = Engine.OpenSynthetic("e38-good");
        MainWindow window = await ShowAsync(opened.Path);
        string[] always = ["FileMenu", "OpenItem", "SaveItem", "SaveAsItem", "ExitItem", "SettingsMenu", "ModeItem", "ToolsMenu", "HelpMenu", "AboutItem", "OpenButton", "SaveButton", "AutodetectBox", "SegmentGrid", "LogTab"];
        string[] basic = ["ChecksumMenu", "InfoMenu", "AllSettingsItem", "MoreSettingsItem", "FixButton", "LogToDisplayBox", "LogToFileBox", "SearchLogButton", "SaveLogButton", "AllSegmentsTab"];
        string[] advanced = ["RememberSizeItem", "DebugTab", "BadSegmentsTab", "SearchBar"];
        bool Shown(string name)
        {
            Control control = window.FindControl<Control>(name)!;
            return control is MenuItem ? control.IsVisible : control.IsEffectivelyVisible;
        }
        foreach (var (item, mode) in new[] { ("TouristItem", 0), ("AdvancedItem", 2), ("BasicItem", 1), ("TouristItem", 0) })
        {
            ClickMode(window, item);
            Assert.Equal(mode.ToString(), Stored("WorkingMode"));
            Assert.Equal([item], new[] { "TouristItem", "BasicItem", "AdvancedItem" }.Where(i => MenuItemOf(window, i).IsChecked));
            Assert.Equal([.. always, .. mode > 0 ? basic : [], .. mode > 1 ? advanced : []], always.Concat(basic).Concat(advanced).Where(Shown));
            Screenshot(window, "mode-" + item[..^4].ToLowerInvariant());
        }
        // The open tab goes away, so the log is shown again.
        ClickMode(window, "AdvancedItem");
        Open(window, "BadSegmentsTab");
        ClickMode(window, "BasicItem");
        Assert.Same(Find<TabItem>(window, "LogTab"), Find<TabControl>(window, "Tabs").SelectedItem);
        Open(window, "AllSegmentsTab");
        ClickMode(window, "AdvancedItem");
        Assert.Same(Find<TabItem>(window, "AllSegmentsTab"), Find<TabControl>(window, "Tabs").SelectedItem);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.rememberWindowSizeToolStripMenuItem.Click")]
    [Trait("Parity", "setting:MainWindowPersistence")]
    [Trait("Parity", "setting:MainWindowSize")]
    [Trait("Parity", "setting:MainWindowLocation")]
    [Trait("Parity", "setting:MainWindowState")]
    [Trait("Parity", "setting:PatcherSplitterDistance")]
    [Trait("Parity", "action:FrmPatcher.this.FormClosing")]
    [Trait("Parity", "action:FrmPatcher.this.Load")]
    [Trait("Parity", "method:FrmPatcher.ctor()")]
    public async Task Window_opens_where_and_how_it_was_closed()
    {
        var stored = Upatcher.AppSettings.MainWindowSize;
        MainWindow window = await ShowAsync();
        (window.Width, window.Height) = (900, 600);
        window.Close();
        // Nothing is stored while the switch is off.
        Assert.Equal(stored, Upatcher.AppSettings.MainWindowSize);
        window = await ShowAsync();
        Assert.Equal(new Size(1280, 760), window.ClientSize);
        ClickMenu(window, "SettingsMenu", "RememberSizeItem");
        Assert.Equal("true", Stored("MainWindowPersistence"));

        (window.Width, window.Height, window.Position) = (1000, 640, new PixelPoint(40, 30));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new Size(1000, 640), window.ClientSize);
        var splitter = window.GetVisualDescendants().OfType<GridSplitter>().Single();
        double before = Find<Grid>(window, "SplitGrid").RowDefinitions[0].ActualHeight;
        Point handle = splitter.TranslatePoint(new Point(300, 2), window)!.Value;
        window.MouseDown(handle, MouseButton.Left);
        window.MouseMove(handle + new Point(0, -85));
        window.MouseUp(handle + new Point(0, -85), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.Close();
        Assert.Equal(("1000", "640", "40", "30", "Normal"), (Stored2("MainWindowSize", "Width"), Stored2("MainWindowSize", "Height"),
            Stored2("MainWindowLocation", "X"), Stored2("MainWindowLocation", "Y"), Stored("MainWindowState")));
        Assert.InRange(int.Parse(Stored("PatcherSplitterDistance")), before - 87, before - 83);

        // Maximized, but it goes back to the size from before.
        window = await ShowAsync();
        Assert.Equal((new Size(1000, 640), new PixelPoint(40, 30), WindowState.Normal), (window.ClientSize, window.Position, window.WindowState));
        Assert.Equal(double.Parse(Stored("PatcherSplitterDistance")), Find<Grid>(window, "SplitGrid").RowDefinitions[0].ActualHeight);
        // Windows reports the new size first, and only then that the window is maximized.
        SystemHandler<Action<Size, WindowResizeReason>>(window, "Resized")(new Size(1600, 900), WindowResizeReason.Unspecified);
        window.WindowState = WindowState.Maximized;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new Size(1600, 900), window.ClientSize);
        window.Close();
        Assert.Equal(("Maximized", "1000", "40"), (Stored("MainWindowState"), Stored2("MainWindowSize", "Width"), Stored2("MainWindowLocation", "X")));
        window = await ShowAsync();
        Assert.Equal(WindowState.Maximized, window.WindowState);
        window.Close();

        // A screen that is gone must not hide the window.
        Upatcher.AppSettings.MainWindowLocation = new System.Drawing.Point(-30000, 50);
        Upatcher.AppSettings.MainWindowState = System.Windows.Forms.FormWindowState.Normal;
        window = await ShowAsync();
        Assert.Contains(window.Screens.All, s => s.Bounds.Contains(window.Position));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(600, 600)]
    [InlineData(5000, -40)]
    [InlineData(3, 40)]
    public async Task Both_halves_shrink_with_the_window(int stored, int expected)
    {
        (Upatcher.AppSettings.MainWindowPersistence, Upatcher.AppSettings.PatcherSplitterDistance) = (true, stored);
        Upatcher.AppSettings.MainWindowSize = new System.Drawing.Size(1200, 1000);
        MainWindow window = await ShowAsync();
        var grid = Find<Grid>(window, "SplitGrid");
        double Upper() => grid.RowDefinitions[0].ActualHeight;
        double Space() => grid.Bounds.Height - 5;
        await Until(() => grid.RowDefinitions[0].Height.IsStar, "the window has settled");
        window.UpdateLayout();
        Assert.Equal(expected > 0 ? expected : Space() + expected, Upper(), 0.5);
        double part = Upper() / Space();
        window.Height = 600;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(600, window.ClientSize.Height);
        Assert.Equal(part, Upper() / Space(), 0.01);
        window.Close();
    }

    /// <summary>What the system calls when something happens to a window, for what other code cannot bring about.</summary>
    private static T SystemHandler<T>(Window window, string name) where T : Delegate
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        object system = typeof(TopLevel).GetProperty("PlatformImpl", any)!.GetValue(window)!;
        return (T)system.GetType().GetProperty(name, any)!.GetValue(system)!;
    }

    private string Stored2(string setting, string part) => XDocument.Load(SettingsFile).Root!.Element(setting)!.Element(part)!.Value;

    [AvaloniaFact]
    [Trait("Parity", "setting:ConfirmProgramExit")]
    [Trait("Parity", "action:FrmPatcher.this.FormClosing")]
    public async Task Exit_is_confirmed_when_the_setting_says_so()
    {
        Upatcher.AppSettings.ConfirmProgramExit = true;
        MainWindow window = await ShowAsync();
        window.Close();
        Assert.Contains("Close patcher?", await Answer(window, "No"));
        Assert.True(window.IsVisible);
        ClickMenu(window, "FileMenu", "ExitItem");
        Assert.Contains("Close patcher?", await Answer(window, "Yes"));
        await Until(() => !window.IsVisible, "the window closes");

        // Nobody can answer when the system shuts down.
        window = await ShowAsync();
        Assert.False(SystemHandler<Func<WindowCloseReason, bool>>(window, "Closing")(WindowCloseReason.OSShutdown));
        Assert.False(window.IsVisible);

        // With unsaved changes there is only that question.
        using OpenedBin opened = Engine.OpenSynthetic("e38-badsum");
        window = await ShowAsync(opened.Path);
        await window.ViewModel.FixAsync();
        await CloseWithoutSaving(window);
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.allSettingsToolStripMenuItem.Click")]
    [Trait("Parity", "action:FrmPatcher.moreSettingsToolStripMenuItem.Click")]
    public async Task Settings_windows_change_what_the_main_window_does()
    {
        MainWindow window = await ShowAsync();
        ClickMenu(window, "SettingsMenu", "MoreSettingsItem");
        await Until(() => window.OwnedWindows.Count == 1, "the settings open");
        var more = Assert.IsType<MoreSettingsWindow>(window.OwnedWindows[0]);
        Click(more, Find<CheckBox>(more, "DisableFixBox"));
        Click(more, Find<Button>(more, "CancelButton"));
        await Until(() => window.OwnedWindows.Count == 0, "the settings close");
        Assert.True(MenuItemOf(window, "FixWhenSavingItem").IsChecked);

        ClickMenu(window, "SettingsMenu", "MoreSettingsItem");
        await Until(() => window.OwnedWindows.Count == 1, "the settings open");
        more = Assert.IsType<MoreSettingsWindow>(window.OwnedWindows[0]);
        Click(more, Find<CheckBox>(more, "DisableFixBox"));
        Click(more, Find<Button>(more, "OkButton"));
        await Until(() => window.OwnedWindows.Count == 0, "the settings close");
        Assert.Equal("true", Stored("DisableAutoFixChecksum"));
        Assert.False(MenuItemOf(window, "FixWhenSavingItem").IsChecked);
        Assert.Contains("Settings saved", LogOf(window));

        // All settings: here the mode and the debug text, which show at once.
        async Task Change(string button)
        {
            ClickMenu(window, "SettingsMenu", "AllSettingsItem");
            await Until(() => window.OwnedWindows.Count == 1, "the settings open");
            var all = Assert.IsType<PropertyWindow>(window.OwnedWindows[0]);
            var rows = Find<DataGrid>(all, "PropertyGrid").ItemsSource.Cast<PropertyRow>().ToDictionary(r => r.Name);
            rows["WorkingMode"].Text = "1";
            rows["DebugOn"].IsYes = true;
            rows["PatcherLogFont"].Text = "Courier New;15;Bold";
            Click(all, Find<Button>(all, button));
            await Until(() => window.OwnedWindows.Count == 0, "the settings close");
        }
        var log = Find<LogView>(window, "LogText");
        await Change("CancelButton");
        Assert.Equal((2, false, 12), (Upatcher.AppSettings.WorkingMode, window.ViewModel.DebugToScreen, log.FontSize));
        Assert.Single(LogOf(window), "Settings saved");
        await Change("OkButton");
        Assert.Equal((20, FontWeight.Bold), (log.FontSize, log.FontWeight));
        Assert.Equal(("1", "true"), (Stored("WorkingMode"), Stored("DebugOn")));
        Assert.True(MenuItemOf(window, "BasicItem").IsChecked);
        Assert.False(Find<TabItem>(window, "DebugTab").IsVisible);
        Assert.True(window.ViewModel.DebugToScreen);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.aboutToolStripMenuItem.Click")]
    [Trait("Parity", "action:FrmPatcher.creditsToolStripMenuItem.Click")]
    [Trait("Parity", "action:FrmPatcher.homepageToolStripMenuItem.Click")]
    public async Task Help_menu_shows_about_credits_and_the_homepage()
    {
        var opened = new List<string>();
        Links.Launch = (_, address) =>
        {
            opened.Add(address.ToString());
            return Task.FromResult(true);
        };
        MainWindow window = await ShowAsync();
        ClickMenu(window, "HelpMenu", "AboutItem");
        await Until(() => window.OwnedWindows.Count == 1, "About opens");
        Assert.IsType<AboutWindow>(window.OwnedWindows[0]).Close();
        await Until(() => window.OwnedWindows.Count == 0, "About closes");
        ClickMenu(window, "HelpMenu", "CreditsItem");
        await Until(() => window.OwnedWindows.Count == 1, "Credits open");
        Assert.IsType<CreditsWindow>(window.OwnedWindows[0]).Close();
        await Until(() => window.OwnedWindows.Count == 0, "Credits close");
        string credits = CreditsWindow.FileName;
        CreditsWindow.FileName = Target("Credits.rtf");
        ClickMenu(window, "HelpMenu", "CreditsItem");
        CreditsWindow.FileName = credits;
        Assert.StartsWith("The credits cannot be shown, because Credits.rtf could not be read. It is missing in ", Text(window, "StatusText"));
        ClickMenu(window, "HelpMenu", "HomepageItem");
        await Until(() => opened.Count == 1, "the homepage opens");
        Assert.Equal(["https://universalpatcher.net/"], opened);
        window.Close();
    }

    // ---------------------------------------------------------------- lists of segments

    [AvaloniaFact]
    [Trait("Parity", "method:FrmPatcher.RefreshFileInfo()")]
    [Trait("Parity", "method:FrmPatcher.RefreshBadChkFile()")]
    [Trait("Parity", "action:FrmPatcher.btnRefreshFileinfo.Click")]
    [Trait("Parity", "action:FrmPatcher.btnRefreshBadChkFile.Click")]
    [Trait("Parity", "action:FrmPatcher.btnClear.Click")]
    [Trait("Parity", "action:FrmPatcher.btnClearBadchkFile.Click")]
    [Trait("Parity", "action:FrmPatcher.checkAutorefreshFileinfo.CheckedChanged")]
    [Trait("Parity", "control:FrmPatcher.chkAutoRefreshBadChkFile")]
    [Trait("Parity", "setting:AutorefreshFileinfo")]
    [Trait("Parity", "action:FrmPatcher.dataFileInfo.DataError>DataGridView_DataError")]
    [Trait("Parity", "action:FrmPatcher.dataBadChkFile.DataError>DataGridView_DataError")]
    public async Task Segments_of_all_files_are_listed()
    {
        using OpenedBin good = Engine.OpenSynthetic("p01-p59-good"), bad = Engine.OpenSynthetic("e38-badsum");
        Upatcher.SegmentList.Clear();
        Upatcher.BadChkFileList.Clear();
        MainWindow window = await ShowAsync(good.Path);
        var (all, wrong) = (Find<TabItem>(window, "AllSegmentsTab"), Find<TabItem>(window, "BadSegmentsTab"));
        int first = Upatcher.SegmentList.Count;
        Assert.Equal(($"File info ({first})", "Bad checksums"), (all.Header, wrong.Header));
        await window.ViewModel.OpenAsync(bad.Path);
        int both = Upatcher.SegmentList.Count;
        Assert.True(both > first && Upatcher.BadChkFileList.Count > 0);
        Assert.Equal(($"File info ({both})", $"Bad checksums ({Upatcher.BadChkFileList.Count})"), (all.Header, wrong.Header));

        Open(window, "AllSegmentsTab");
        var grid = Find<SegmentListView>(window, "AllSegmentsGrid");
        // The columns of the original, in its order, with the values of the segment.
        string[] names = typeof(StaticSegmentInfo).GetProperties().Select(p => p.Name).ToArray();
        Assert.Equal(names.Length, grid.Columns.Count);
        Screenshot(window, "all-segments");
        StaticSegmentInfo row = Upatcher.SegmentList[first];
        for (int i = 0; i < names.Length; i++)
        {
            grid.ScrollIntoView(row, grid.Columns[i]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((names[i], typeof(StaticSegmentInfo).GetProperty(names[i])!.GetValue(row) ?? ""), (names[i], ((TextBlock)grid.Columns[i].GetCellContent(row)!).Text ?? ""));
        }

        // Without automatic refresh the list stays as it is until the button is clicked. Only this switch is stored.
        Click(window, Find<CheckBox>(window, "AutoRefreshBox"));
        Assert.Equal("false", Stored("AutorefreshFileinfo"));
        await Press(window, "ClearSegmentsButton");
        Assert.Equal("File info", all.Header);
        Assert.Empty(Upatcher.SegmentList);
        await window.ViewModel.OpenAsync(good.Path);
        Assert.Equal("File info", all.Header);
        await Press(window, "RefreshSegmentsButton");
        Assert.Equal($"File info ({first})", all.Header);

        Open(window, "BadSegmentsTab");
        Click(window, Find<CheckBox>(window, "AutoRefreshBadBox"));
        await Press(window, "ClearBadButton");
        Assert.Equal("Bad checksums", wrong.Header);
        await window.ViewModel.OpenAsync(bad.Path);
        Assert.Equal("Bad checksums", wrong.Header);
        await Press(window, "RefreshBadButton");
        Assert.Equal($"Bad checksums ({Upatcher.BadChkFileList.Count})", wrong.Header);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.btnSaveCSV.Click")]
    [Trait("Parity", "action:FrmPatcher.btnSaveDecCsv.Click")]
    [Trait("Parity", "action:FrmPatcher.btnSaveCsvBadChkFile.Click")]
    [Trait("Parity", "format:filter/CsvFilter")]
    public async Task Lists_are_saved_as_csv()
    {
        using OpenedBin bad = Engine.OpenSynthetic("e38-badsum");
        Upatcher.SegmentList.Clear();
        Upatcher.BadChkFileList.Clear();
        using OpenedBin good = Engine.OpenSynthetic("p01-p59-good");
        MainWindow window = await ShowAsync(bad.Path);
        await window.ViewModel.OpenAsync(good.Path);
        Assert.InRange(Upatcher.BadChkFileList.Count, 1, Upatcher.SegmentList.Count - 1);
        string target = Target("list.csv"), expected = Target("expected.csv");
        window.Storage = FakeStorage.With(_ => [target], out FakeStorage picker);
        foreach (var (tab, button, isBad, asDecimal) in new[] { ("AllSegmentsTab", "SaveCsvButton", false, false), ("AllSegmentsTab", "SaveDecimalCsvButton", false, true), ("BadSegmentsTab", "SaveBadCsvButton", true, false) })
        {
            Open(window, tab);
            await Press(window, button);
            SegmentListCsv.Write(expected, isBad ? Upatcher.BadChkFileList : Upatcher.SegmentList, asDecimal);
            Assert.Equal(File.ReadAllText(expected), File.ReadAllText(target));
            Assert.Equal("Saved list.csv.", Text(window, "StatusText"));
            Assert.Contains("Writing to file: list.csv [OK]", LogOf(window));
            var asked = Assert.IsType<Avalonia.Platform.Storage.FilePickerSaveOptions>(picker.Asked);
            Assert.Equal(("csv", "CSV files (*.csv)"), (asked.DefaultExtension, asked.FileTypeChoices![0].Name));
            File.Delete(target);
        }
        window.Storage = FakeStorage.With(_ => []);
        await Press(window, "SaveBadCsvButton");
        Assert.Equal("Saved list.csv.", Text(window, "StatusText"));
        Assert.False(File.Exists(target));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.dataFileInfo.CellContentDoubleClick")]
    [Trait("Parity", "action:FrmPatcher.dataBadChkFile.CellContentDoubleClick")]
    [Trait("Parity", "native:shell32.dll/SHOpenFolderAndSelectItems>Helpers")]
    [Trait("Parity", "native:shell32.dll/SHParseDisplayName>Helpers")]
    public async Task Double_click_shows_the_file_in_its_folder()
    {
        var started = new List<ProcessStartInfo>();
        FileManager.Run = start =>
        {
            started.Add(start);
            return Task.FromResult(0);
        };
        using OpenedBin bad = Engine.OpenSynthetic("e38-badsum");
        Upatcher.SegmentList.Clear();
        MainWindow window = await ShowAsync(bad.Path);
        foreach (var (tab, name) in new[] { ("AllSegmentsTab", "AllSegmentsGrid"), ("BadSegmentsTab", "BadSegmentsGrid") })
        {
            Open(window, tab);
            started.Clear();
            var grid = Find<SegmentListView>(window, name);
            window.UpdateLayout();
            Click(window, grid.GetVisualDescendants().OfType<DataGridColumnHeader>().First(h => h.IsVisible && h.Bounds.Width > 20), 2);
            Assert.Empty(started);
            Click(window, grid.GetVisualDescendants().OfType<DataGridCell>().First(), 2);
            await Until(() => started.Count == 1, "the file manager starts");
            Assert.Contains(Path.GetFileName(bad.Path), started[0].Arguments + string.Join(" ", started[0].ArgumentList));
        }
        // When there is no file manager the window says so, and when the folder is gone.
        FileManager.Run = _ => throw new System.ComponentModel.Win32Exception("no such program");
        Click(window, Find<SegmentListView>(window, "BadSegmentsGrid").GetVisualDescendants().OfType<DataGridCell>().First(), 2);
        await Until(() => Text(window, "StatusText").StartsWith("The folder could not be opened"), "the message appears");
        Assert.Equal("The folder could not be opened: no such program", Text(window, "StatusText"));
        Upatcher.SegmentList[0].FileName = Path.Combine(Engine.DataFolder, "gone", "x.bin");
        await Assert.ThrowsAsync<IOException>(() => FileManager.RevealAsync(Upatcher.SegmentList[0].FileName));
        window.Close();
    }

    [Theory]
    [Trait("Parity", "native:shell32.dll/SHOpenFolderAndSelectItems>Helpers")]
    [Trait("Parity", "native:shell32.dll/SHParseDisplayName>Helpers")]
    [Trait("Parity", "action:FrmPatcher.dataFileInfo.CellContentDoubleClick")]
    [Trait("Parity", "action:FrmPatcher.dataBadChkFile.CellContentDoubleClick")]
    [InlineData(true, false, true, "explorer.exe /select,\"/up/a, b.bin\"")]
    [InlineData(true, false, false, "explorer.exe \"/up\"")]
    [InlineData(false, true, true, "open -R|/up/a, b.bin")]
    [InlineData(false, true, false, "open /up")]
    [InlineData(false, false, true, "dbus-send --session|--print-reply|--dest=org.freedesktop.FileManager1|/org/freedesktop/FileManager1|org.freedesktop.FileManager1.ShowItems|array:string:file:///up/a%2C%20b.bin|string:", "xdg-open /up")]
    [InlineData(false, false, false, "xdg-open /up")]
    public void Each_system_has_its_own_way_to_show_a_file(bool windows, bool mac, bool exists, params string[] expected)
    {
        string root = OperatingSystem.IsWindows() ? "C:" : "";
        Assert.Equal(expected, FileManager.Commands(root + "/up/a, b.bin", root + "/up", exists, windows, mac)
            .Select(c => (c.FileName + " " + (c.Arguments != "" ? c.Arguments : string.Join("|", c.ArgumentList))).Replace("C:/", "/").Replace("file:////", "file:///")));
    }

    // ---------------------------------------------------------------- search for bytes

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.btnCustomSearch.Click")]
    [Trait("Parity", "action:FrmPatcher.btnCustomSearchNext.Click")]
    [Trait("Parity", "action:FrmPatcher.btnCustomFindAll.Click")]
    [Trait("Parity", "action:FrmPatcher.btnCustomFindStop.Click")]
    [Trait("Parity", "control:FrmPatcher.txtCustomSearchString")]
    [Trait("Parity", "control:FrmPatcher.txtCustomSearchStartAddress")]
    [Trait("Parity", "method:FrmPatcher.ShowCustomSearchResult(uint)")]
    public async Task Bytes_are_found_in_the_open_file()
    {
        string file = Target("search.bin");
        byte[] bin = new byte[0x20000];
        void Put(int at) => new byte[] { 0x4E, 0x75, (byte)at, 0xFF }.CopyTo(bin, at);
        foreach (int at in new[] { 0x0002, 0x1003, 0x1FFFC })
            Put(at);
        File.WriteAllBytes(file, bin);
        MainWindow window = await ShowAsync();
        Assert.All(new[] { "SearchButton", "SearchNextButton", "SearchAllButton" }, b => Assert.False(Find<Button>(window, b).IsEnabled));
        window.Storage = FakeStorage.With(_ => []);
        await window.ViewModel.OpenAsync(file);
        var (bytes, start) = (Find<TextBox>(window, "SearchBytesBox"), Find<TextBox>(window, "SearchStartBox"));
        Assert.Equal("0", start.Text);
        string[] New(ref int seen)
        {
            string[] log = LogOf(window), added = log[seen..^1];
            seen = log.Length - 1;
            return added;
        }
        int seen = 0;
        New(ref seen);

        bytes.Text = "4e 75 * FF";
        await Press(window, "SearchButton");
        Assert.Equal("Found at address 2.", Text(window, "StatusText"));
        Assert.Equal(["Found at address: 2", "00 00 4E 75 02 FF 00 00 00 00 00 "], New(ref seen));
        await Press(window, "SearchNextButton");
        Assert.Equal(["Found at address: 1003", "00 00 00 00 00 4E 75 03 FF 00 00 00 00 00 "], New(ref seen));
        await Press(window, "SearchNextButton");
        // At the end of the file there is nothing more to show.
        Assert.Equal(["Found at address: 1FFFC", "00 00 00 00 00 4E 75 FC FF "], New(ref seen));
        await Press(window, "SearchNextButton");
        Assert.Equal(["Not found"], New(ref seen));
        Assert.Equal("Not found.", Text(window, "StatusText"));

        // Enter searches, from the address on.
        start.Text = "3";
        start.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Until(() => !window.ViewModel.IsBusy, "the search ends");
        Assert.Equal("Found at address 1003.", Text(window, "StatusText"));
        New(ref seen);
        start.Text = "";
        await Press(window, "SearchAllButton");
        Assert.Equal(["Found at address: 2", "Found at address: 1003", "Found at address: 1FFFC", "Done"], New(ref seen).Where(l => !l.StartsWith("00")));
        Assert.Equal("Found 3 times.", Text(window, "StatusText"));
        Assert.False(Find<Button>(window, "StopSearchButton").IsVisible);
        Screenshot(window, "search-bytes");

        // What cannot be read is refused. The original searches for 00 then.
        foreach (var (what, from, problem) in new[] { ("4E G5", "", "G5 is not a byte."), ("", "", "Enter the bytes"), ("4E", "xyz", "The start address xyz is not a hex number.") })
        {
            (bytes.Text, start.Text) = (what, from);
            await Press(window, "SearchButton");
            Assert.StartsWith(problem, Text(window, "StatusText"));
            Assert.DoesNotContain(New(ref seen), l => l.StartsWith("Found"));
        }

        // Stop ends a long search: these are 130,000 places. The click comes as soon as the first ones are shown.
        (bytes.Text, start.Text) = ("00", "0");
        void Stop(IReadOnlyList<LogPiece> pieces)
        {
            var stop = Find<Button>(window, "StopSearchButton");
            if (stop.IsVisible)
                stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        window.ViewModel.Logged += Stop;
        await Press(window, "SearchAllButton");
        window.ViewModel.Logged -= Stop;
        Assert.StartsWith("Stopped. Found ", Text(window, "StatusText"));
        Assert.Equal("Stopped", New(ref seen)[^1]);
        // That was only for this search.
        bytes.Text = "4E 75";
        await Press(window, "SearchAllButton");
        Assert.Equal("Found 3 times.", Text(window, "StatusText"));

        // When the search was through already, "Stop" does not make it an unfinished one.
        void StopAtTheEnd(object? sender, UPLogger.UPLogString e)
        {
            if (e.LogText.Contains("Done"))
                window.ViewModel.StopSearch();
        }
        Helpers.uPLogger.UpLogUpdated += StopAtTheEnd;
        await Press(window, "SearchAllButton");
        Helpers.uPLogger.UpLogUpdated -= StopAtTheEnd;
        Assert.Equal("Found 3 times.", Text(window, "StatusText"));

        // "Find next" starts anew in another file.
        string other = Target("other.bin");
        File.WriteAllBytes(other, [0, 0, 0, 0, 0, 0x4E, 0x75, 0]);
        await window.ViewModel.OpenAsync(other);
        await Press(window, "SearchNextButton");
        Assert.Equal("Found at address 5.", Text(window, "StatusText"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Closing_the_window_ends_a_long_search()
    {
        string file = Target("zeros.bin");
        File.WriteAllBytes(file, new byte[0x20000]);
        MainWindow window = await ShowAsync();
        await window.ViewModel.OpenAsync(file);
        Find<TextBox>(window, "SearchBytesBox").Text = "00";
        int found = 0;
        void Count(object? sender, UPLogger.UPLogString e)
        {
            if (e.LogText.StartsWith("Found") && found++ == 0)
                Dispatcher.UIThread.Post(window.Close);
        }
        Helpers.uPLogger.UpLogUpdated += Count;
        try
        {
            Click(window, Find<Button>(window, "SearchAllButton"));
            await Until(() => !window.IsVisible, "the window closes");
        }
        finally
        {
            Helpers.uPLogger.UpLogUpdated -= Count;
        }
        Assert.InRange(found, 1, 0x1FFFF);
    }

    // ---------------------------------------------------------------- held keys

    [AvaloniaFact]
    public async Task Engine_knows_which_keys_are_held()
    {
        MainWindow window = await ShowAsync();
        static System.Windows.Forms.Keys Held() => System.Windows.Forms.Control.ModifierKeys;
        Assert.Equal(System.Windows.Forms.Keys.None, Held());
        window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None);
        Assert.Equal(System.Windows.Forms.Keys.Shift, Held());
        window.KeyReleaseQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Shift);
        Assert.Equal(System.Windows.Forms.Keys.None, Held());
        // A key that went down in another window: the click tells.
        Point tab = Find<TabItem>(window, "LogTab").TranslatePoint(new Point(10, 10), window)!.Value;
        window.MouseDown(tab, MouseButton.Left, RawInputModifiers.Shift | RawInputModifiers.Control);
        window.MouseUp(tab, MouseButton.Left, RawInputModifiers.Shift | RawInputModifiers.Control);
        Assert.Equal(System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.Control, Held());
        Click(window, Find<TabItem>(window, "LogTab"));
        Assert.Equal(System.Windows.Forms.Keys.None, Held());
        // And so does a file that is dropped.
        var file = new DataTransfer();
        file.Add(DataTransferItem.CreateFile(FakeFile.At(Target("gone.bin"))));
        foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.Drop })
            window.DragDrop(new Point(400, 300), step, file, DragDropEffects.Copy, RawInputModifiers.Shift);
        Assert.Equal(System.Windows.Forms.Keys.Shift, Held());
        await Until(() => !window.ViewModel.IsBusy, "the file is looked for");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Clicks_go_before_log_text()
    {
        MainWindow window = await ShowAsync();
        var order = new List<string>();
        window.ViewModel.Logged += _ => order.Add("log");
        window.ViewModel.Append(new LogPiece("text"));
        Dispatcher.UIThread.Post(() => order.Add("click"), DispatcherPriority.Input);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["click", "log"], order);
        window.Close();
    }
}
