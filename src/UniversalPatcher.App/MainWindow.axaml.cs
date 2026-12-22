using System.Windows.Forms;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace UniversalPatcher.App;

public sealed partial class MainWindow : Window
{
    private static readonly string[] BinPatterns = ["*.bin", "*.phz", "*.cal", "*.tun", "*.ols"];
    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        ViewModel = new MainViewModel(action => Dispatcher.UIThread.Post(action));
        DataContext = ViewModel;
        InitializeComponent();
        ViewModel.Log.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(LogScroll.ScrollToEnd, DispatcherPriority.Background);
        AddHandler(DragDrop.DropEvent, OnDrop);

        // Engine code calls these from its worker thread and waits for the answer.
        HostServices.Ask = question => Dispatcher.UIThread.InvokeAsync(() => ChoiceDialog.AskAsync(this, question)).GetAwaiter().GetResult();
        PhzFile.SelectControllerHandler = phz => Dispatcher.UIThread.InvokeAsync(() => ChoiceDialog.PickControllerAsync(this, phz)).GetAwaiter().GetResult();
    }

    /// <summary>Loads the definitions, then opens the file given on the command line, if any.</summary>
    public async void Start(string dataFolder, string? file)
    {
        await ViewModel.InitializeAsync(dataFolder);
        if (file != null && ViewModel.IsReady)
            await ViewModel.OpenAsync(file);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open bin file",
            FileTypeFilter =
            [
                new FilePickerFileType("Bin files") { Patterns = BinPatterns, AppleUniformTypeIdentifiers = ["public.data"], MimeTypes = ["application/octet-stream"] },
                FilePickerFileTypes.All
            ]
        });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
            await ViewModel.OpenAsync(path);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        string? path = e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
        if (path != null && File.Exists(path) && ViewModel.CanOpen)
            await ViewModel.OpenAsync(path);
    }
}
