using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace UniversalPatcher.App;

public sealed partial class MainWindow : Window
{
    private bool askingToClose, mayClose;
    private readonly WindowPlacement placement;
    private readonly DispatcherTimer debugTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    public MainViewModel ViewModel { get; }
    /// <summary>The system's file windows. Replaced in tests, which have none.</summary>
    internal IStorageProvider Storage { get; set; }
    /// <summary>Opens the other windows of the program.</summary>
    internal Shell? Shell { get; init; }

    public MainWindow()
    {
        // Clicks and keys come first, or a flood of log text would keep "Stop" waiting.
        ViewModel = new MainViewModel(action => Dispatcher.UIThread.Post(action, DispatcherPriority.Background));
        DataContext = ViewModel;
        InitializeComponent();
        Storage = StorageProvider;
        ViewModel.Logged += LogText.Append;
        ViewModel.PropertyChanged += OnViewModelChanged;
        AllSegmentsGrid.FileWanted += ShowInFileManager;
        BadSegmentsGrid.FileWanted += ShowInFileManager;
        _ = new LogMenu(LogText, ChooseLogFontAsync, SaveLogAsync);
        _ = new LogMenu(DebugText, ChooseDebugFontAsync, SaveDebugAsync);
        AddHandler(DragDrop.DragEnterEvent, OnDrag);
        AddHandler(DragDrop.DragOverEvent, OnDrag);
        AddHandler(DragDrop.DropEvent, OnDrop);

        // Engine code calls these from its worker thread and waits for the answer.
        HostServices.Ask = question => Dispatcher.UIThread.InvokeAsync(() => ChoiceDialog.AskAsync(this, question)).GetAwaiter().GetResult();
        HostServices.PickFiles = request => Dispatcher.UIThread.InvokeAsync(() => FilePicker.PickAsync(Storage, request)).GetAwaiter().GetResult();
        HostServices.ChooseDefinitions = request => Dispatcher.UIThread.InvokeAsync(() => DefinitionsDialog.AskAsync(this, request)).GetAwaiter().GetResult();
        HostServices.ChooseFile = request => Dispatcher.UIThread.InvokeAsync(() => ChooseFileDialog.AskAsync(this, request.Title, request.Prompt, request.Files, request.SelectedFile)).GetAwaiter().GetResult();
        HostServices.ModifierKeys = () => heldKeys;
        PhzFile.SelectControllerHandler = phz => Dispatcher.UIThread.InvokeAsync(() => ControllerDialog.AskAsync(this, phz)).GetAwaiter().GetResult();
        AddHandler(KeyDownEvent, OnModifiers, RoutingStrategies.Tunnel, true);
        AddHandler(KeyUpEvent, OnModifiers, RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, OnModifiers, RoutingStrategies.Tunnel, true);

        UpatcherSettings settings = Upatcher.AppSettings;
        placement = new WindowPlacement(this, settings.MainWindowSize, settings.MainWindowLocation, settings.MainWindowState);
        if (settings.MainWindowPersistence && settings.PatcherSplitterDistance > 0)
            SplitGrid.RowDefinitions[0].Height = new GridLength(settings.PatcherSplitterDistance);
        placement.Settled += ShareSpace;
        UseFonts();
        debugTimer.Tick += OnDebugTimer;
        ViewModel.ListenToDebug(settings.DebugOn);
        debugTimer.IsEnabled = settings.DebugOn;
    }

    /// <summary>Loads the definitions, then opens the files given on the command line, if any.</summary>
    /// <param name="problem">Something the user has to know about the start.</param>
    public async void Start(Func<string> findDataFolder, IReadOnlyList<string> files, string problem = "")
    {
        await ViewModel.InitializeAsync(findDataFolder);
        if (problem != "")
            ViewModel.Tell(problem);
        await OpenAllAsync(files);
    }

    private async Task OpenAllAsync(IEnumerable<string> files)
    {
        foreach (string file in files)
            await ViewModel.OpenAsync(file);
    }

    // The columns of a DataGrid are not part of the window's tree, so they cannot be bound.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        void SetVisible(string header, bool visible) => SegmentGrid.Columns.Single(c => (string)c.Header == header).IsVisible = visible;
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.ShowRange): SetVisible("Address", ViewModel.ShowRange); break;
            case nameof(MainViewModel.ShowSize): SetVisible("Size (hex)", ViewModel.ShowSize); break;
            case nameof(MainViewModel.ShowChecksum1): SetVisible("Checksum 1", ViewModel.ShowChecksum1); break;
            case nameof(MainViewModel.ShowChecksum2): SetVisible("Checksum 2", ViewModel.ShowChecksum2); break;
            case nameof(MainViewModel.DebugToScreen): debugTimer.IsEnabled = ViewModel.DebugToScreen; break;
            // The tab that was open may be hidden now.
            case nameof(MainViewModel.IsAdvanced): Tabs.SelectedItem = Tabs.SelectedItem is TabItem { IsVisible: true } open ? open : LogTab; break;
        }
    }

    // ---------------------------------------------------------------- menu and buttons

    private async void OnOpenClick(object? sender, RoutedEventArgs e) => await ViewModel.PickAndOpenAsync();
    private async void OnSaveClick(object? sender, RoutedEventArgs e) => await ViewModel.SaveAsync();
    private async void OnSaveAsClick(object? sender, RoutedEventArgs e) => await ViewModel.SaveAsAsync();
    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();
    private async void OnFixClick(object? sender, RoutedEventArgs e) => await ViewModel.FixAsync();
    private async void OnLogInfoClick(object? sender, RoutedEventArgs e) => await ViewModel.InfoToLogAsync();

    private async void OnFixFilesClick(object? sender, RoutedEventArgs e)
    {
        if (await FileSelectionWindow.AskAsync(this, "Fix checksums!") is { } files)
            await ViewModel.FixFilesAsync(files);
    }

    private async void OnLogInfoOfFilesClick(object? sender, RoutedEventArgs e)
    {
        if (await FileSelectionWindow.AskAsync(this, "OK") is { } files)
            await ViewModel.InfoOfFilesToLogAsync(files);
    }

    private async void OnAutodetectClick(object? sender, RoutedEventArgs e)
    {
        await ViewModel.SetAutodetectAsync(AutodetectBox.IsChecked == true);
        // The choice of a config may have been cancelled.
        AutodetectBox.IsChecked = ViewModel.AutodetectConfig;
    }

    // ---------------------------------------------------------------- settings and help

    private void OnModeClick(object? sender, RoutedEventArgs e) =>
        ViewModel.Change(s => s.WorkingMode = sender == TouristItem ? 0 : sender == BasicItem ? 1 : 2);

    private async void OnAllSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (await PropertyWindow.AskAsync(this, Upatcher.AppSettings, "All settings", canReset: true))
            Use(Upatcher.AppSettings);
    }

    private async void OnMoreSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (await MoreSettingsWindow.AskAsync(this, Upatcher.AppSettings) is { } changed)
            Use(changed);
    }

    private void Use(UpatcherSettings settings)
    {
        ViewModel.UseSettings(settings);
        UseFonts();
    }

    private void OnLauncherClick(object? sender, RoutedEventArgs e) => Shell?.ShowLauncher();
    private async void OnAboutClick(object? sender, RoutedEventArgs e) => await AboutWindow.ShowAsync(this);

    private async void OnCreditsClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            await CreditsWindow.ShowAsync(this);
        }
        catch (IOException ex)
        {
            ViewModel.Tell(ex.Message);
        }
    }

    private async void OnHomepageClick(object? sender, RoutedEventArgs e) => await Links.OpenAsync(this, Links.Homepage);

    // ---------------------------------------------------------------- log and debug text

    private void OnSearchLogClick(object? sender, RoutedEventArgs e) => LogText.Search();
    private async void OnSaveLogClick(object? sender, RoutedEventArgs e) => await SaveLogAsync();
    private void OnSearchDebugClick(object? sender, RoutedEventArgs e) => DebugText.Search();
    private async void OnSaveDebugClick(object? sender, RoutedEventArgs e) => await SaveDebugAsync();
    private Task SaveLogAsync() => ViewModel.SaveLogAsync(LogText.Pieces(), Upatcher.AppSettings.PatcherLogFont);
    private Task SaveDebugAsync() => ViewModel.SaveLogAsync(DebugText.Pieces(), Upatcher.AppSettings.DebugFont);

    /// <summary>The box shows whether there is a file, which may not have been created.</summary>
    private void OnLogToFileClick(object? sender, RoutedEventArgs e) => ViewModel.LogToFile = LogToFileBox.IsChecked == true;

    /// <summary>The box and the menu item show whether there is a file. Choosing one may have been cancelled.</summary>
    private async void OnDebugFileClick(object? sender, RoutedEventArgs e) => await ViewModel.SwitchDebugFileAsync();

    private void OnDebugTimer(object? sender, EventArgs e)
    {
        if (ViewModel.TakeDebugText() is { Length: > 0 } text)
            DebugText.Append([new LogPiece(text)]);
    }

    private async Task ChooseLogFontAsync()
    {
        if (await FontDialog.AskAsync(this, Upatcher.AppSettings.PatcherLogFont) is { } font)
            ViewModel.Change(s => s.PatcherLogFont = font);
        UseFonts();
    }

    private async Task ChooseDebugFontAsync()
    {
        if (await FontDialog.AskAsync(this, Upatcher.AppSettings.DebugFont) is { } font)
            ViewModel.Change(s => s.DebugFont = font);
        UseFonts();
    }

    /// <summary>The fonts from the settings. The standard one, Consolas 8, is small and only exists on Windows, so this window then keeps its own.</summary>
    private void UseFonts()
    {
        string standard = new UpatcherSettings().PatcherLogFont.ToString();
        foreach (var (view, font) in new[] { (LogText, Upatcher.AppSettings.PatcherLogFont), (DebugText, Upatcher.AppSettings.DebugFont) })
        {
            bool own = font == null || font.ToString() == standard;
            if (own)
                (view.FontFamily, view.FontSize, view.FontWeight, view.FontStyle) = ((FontFamily)this.FindResource("MonoFont")!, 12, FontWeight.Normal, FontStyle.Normal);
            else
                FontDialog.Apply(font!, view);
            view.Decorations = own ? null : FontDialog.Decorations(font!);
        }
    }

    // ---------------------------------------------------------------- search for bytes

    private async void OnSearchClick(object? sender, RoutedEventArgs e) => await ViewModel.SearchAsync();
    private async void OnSearchNextClick(object? sender, RoutedEventArgs e) => await ViewModel.SearchNextAsync();
    private async void OnSearchAllClick(object? sender, RoutedEventArgs e) => await ViewModel.SearchAllAsync();
    private void OnStopSearchClick(object? sender, RoutedEventArgs e) => ViewModel.StopSearch();

    private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !ViewModel.CanSave)
            return;
        e.Handled = true;
        await ViewModel.SearchAsync();
    }

    // ---------------------------------------------------------------- lists of segments

    private void OnRefreshSegmentsClick(object? sender, RoutedEventArgs e) => ViewModel.RefreshSegments();
    private void OnClearSegmentsClick(object? sender, RoutedEventArgs e) => ViewModel.ClearSegments();
    private async void OnSaveCsvClick(object? sender, RoutedEventArgs e) => await ViewModel.SaveListAsync(bad: false, asDecimal: false);
    private async void OnSaveDecimalCsvClick(object? sender, RoutedEventArgs e) => await ViewModel.SaveListAsync(bad: false, asDecimal: true);
    private void OnRefreshBadClick(object? sender, RoutedEventArgs e) => ViewModel.RefreshBadSegments();
    private void OnClearBadClick(object? sender, RoutedEventArgs e) => ViewModel.ClearBadSegments();
    private async void OnSaveBadCsvClick(object? sender, RoutedEventArgs e) => await ViewModel.SaveListAsync(bad: true, asDecimal: false);

    private async void ShowInFileManager(string file)
    {
        try
        {
            await FileManager.RevealAsync(file);
        }
        catch (IOException ex)
        {
            ViewModel.Tell(ex.Message);
        }
    }

    // ---------------------------------------------------------------- held keys

    private System.Windows.Forms.Keys heldKeys;

    /// <summary>With Shift held, opening a file asks which definitions to load.</summary>
    private void OnModifiers(object? sender, RoutedEventArgs e)
    {
        KeyModifiers held = e switch { KeyEventArgs k => k.KeyModifiers, PointerPressedEventArgs p => p.KeyModifiers, _ => KeyModifiers.None };
        // The event of a modifier key itself still has the state from before.
        if (e is KeyEventArgs { Key: Key.LeftShift or Key.RightShift } shift)
            held = shift.RoutedEvent == KeyDownEvent ? held | KeyModifiers.Shift : held & ~KeyModifiers.Shift;
        heldKeys = Held(held);
    }

    private static System.Windows.Forms.Keys Held(KeyModifiers held) => (held.HasFlag(KeyModifiers.Shift) ? System.Windows.Forms.Keys.Shift : 0)
        | (held.HasFlag(KeyModifiers.Control) ? System.Windows.Forms.Keys.Control : 0)
        | (held.HasFlag(KeyModifiers.Alt) ? System.Windows.Forms.Keys.Alt : 0);

    // ---------------------------------------------------------------- dropped files

    private void OnDrag(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? e.DragEffects & DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is not { Length: > 0 } dropped)
        {
            ViewModel.Tell("Only files can be dropped here.");
            return;
        }
        heldKeys = Held(e.KeyModifiers);
        List<string> paths;
        try
        {
            paths = dropped.Select(FilePicker.LocalPath).ToList();
        }
        catch (IOException ex)
        {
            ViewModel.Tell(ex.Message);
            return;
        }
        // Each is read and written to the log. The last one stays open, as in the original.
        await OpenAllAsync(paths);
    }

    // ---------------------------------------------------------------- closing

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;
        bool byUser = e.CloseReason == WindowCloseReason.WindowClosing;
        if (mayClose || !ViewModel.MustAskBeforeClosing(byUser))
        {
            RememberPlace();
            return;
        }
        e.Cancel = true;
        AskAndClose(byUser);
    }

    private async void AskAndClose(bool byUser)
    {
        if (askingToClose)
            return;
        askingToClose = true;
        mayClose = await ViewModel.MayCloseAsync(byUser);
        askingToClose = false;
        if (mayClose)
            Close();
    }

    /// <summary>
    /// From now on both halves grow and shrink with the window, as in the original. Until then the upper one has its stored height,
    /// which belongs to the size the window had when it was closed: a maximized window may open small and grow a moment later.
    /// </summary>
    private void ShareSpace()
    {
        const double least = 40;    // Enough to see that there is something, and to drag the line.
        var rows = SplitGrid.RowDefinitions;
        double space = SplitGrid.Bounds.Height - rows[1].ActualHeight;
        if (!rows[0].Height.IsAbsolute || space < 2 * least)
            return;
        double upper = Math.Clamp(rows[0].Height.Value, least, space - least);
        (rows[0].Height, rows[2].Height) = (new GridLength(upper, GridUnitType.Star), new GridLength(space - upper, GridUnitType.Star));
    }

    private void RememberPlace()
    {
        if (!Upatcher.AppSettings.MainWindowPersistence)
            return;
        string problem = StoredSettings.Change(s =>
        {
            (s.MainWindowSize, s.MainWindowLocation, s.MainWindowState) = (placement.Size, placement.Place, placement.State);
            s.PatcherSplitterDistance = (int)Math.Round(SplitGrid.RowDefinitions[0].ActualHeight);
        });
        if (problem != "")
            Helpers.LoggerBold(problem);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        debugTimer.Stop();
        ViewModel.Dispose();
    }
}
