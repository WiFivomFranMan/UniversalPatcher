using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace UniversalPatcher.App;

public sealed partial class MainWindow : Window
{
    private bool askingToClose, mayClose;
    public MainViewModel ViewModel { get; }
    /// <summary>The system's file windows. Replaced in tests, which have none.</summary>
    internal IStorageProvider Storage { get; set; }

    public MainWindow()
    {
        ViewModel = new MainViewModel(action => Dispatcher.UIThread.Post(action));
        DataContext = ViewModel;
        InitializeComponent();
        Storage = StorageProvider;
        ViewModel.Logged += LogText.Append;
        ViewModel.PropertyChanged += OnViewModelChanged;
        AddHandler(DragDrop.DragEnterEvent, OnDrag);
        AddHandler(DragDrop.DragOverEvent, OnDrag);
        AddHandler(DragDrop.DropEvent, OnDrop);

        // Engine code calls these from its worker thread and waits for the answer.
        HostServices.Ask = question => Dispatcher.UIThread.InvokeAsync(() => ChoiceDialog.AskAsync(this, question)).GetAwaiter().GetResult();
        HostServices.PickFiles = request => Dispatcher.UIThread.InvokeAsync(() => FilePicker.PickAsync(Storage, request)).GetAwaiter().GetResult();
        PhzFile.SelectControllerHandler = phz => Dispatcher.UIThread.InvokeAsync(() => ControllerDialog.AskAsync(this, phz)).GetAwaiter().GetResult();
    }

    /// <summary>Loads the definitions, then opens the files given on the command line, if any.</summary>
    public async void Start(Func<string> findDataFolder, IReadOnlyList<string> files)
    {
        await ViewModel.InitializeAsync(findDataFolder);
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
        if (e.Cancel || mayClose || !ViewModel.MustAskBeforeClosing)
            return;
        e.Cancel = true;
        AskAndClose();
    }

    private async void AskAndClose()
    {
        if (askingToClose)
            return;
        askingToClose = true;
        mayClose = await ViewModel.MayCloseAsync();
        askingToClose = false;
        if (mayClose)
            Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        ViewModel.Dispose();
    }
}
