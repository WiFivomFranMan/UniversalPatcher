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
        PickFiles = StorageProvider.OpenFilePickerAsync;

        // Engine code calls these from its worker thread and waits for the answer.
        HostServices.Ask = question => Dispatcher.UIThread.InvokeAsync(() => ChoiceDialog.AskAsync(this, question)).GetAwaiter().GetResult();
        PhzFile.SelectControllerHandler = phz => Dispatcher.UIThread.InvokeAsync(() => ChoiceDialog.PickControllerAsync(this, phz)).GetAwaiter().GetResult();
    }

    /// <summary>Shows the system's file picker. Replaced in tests, which have no such window.</summary>
    internal Func<FilePickerOpenOptions, Task<IReadOnlyList<IStorageFile>>> PickFiles { get; set; }

    /// <summary>Loads the definitions, then opens the file given on the command line, if any.</summary>
    public async void Start(Func<string> findDataFolder, IReadOnlyList<string> files)
    {
        await ViewModel.InitializeAsync(findDataFolder);
        await OpenFirstAsync(files);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> picked;
        try
        {
            picked = await PickFiles(new FilePickerOpenOptions
            {
                Title = "Open bin file",
                FileTypeFilter =
                [
                    new FilePickerFileType("Bin files") { Patterns = BinPatterns, AppleUniformTypeIdentifiers = ["public.data"], MimeTypes = ["application/octet-stream"] },
                    FilePickerFileTypes.All
                ]
            });
        }
        catch (Exception ex)
        {
            // For example a Linux desktop without a file chooser service.
            ViewModel.Tell("The file window could not be opened: " + ex.Message);
            return;
        }
        await OpenFirstAsync(picked);
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var dropped = e.DataTransfer.TryGetFiles();
        if (dropped is not { Length: > 0 })
            ViewModel.Tell("Only files can be dropped here.");
        else
            await OpenFirstAsync(dropped);
    }

    private Task OpenFirstAsync(IReadOnlyList<IStorageItem> items)
    {
        if (items.Count > 0 && items[0].TryGetLocalPath() == null)
        {
            ViewModel.Tell(items[0].Name + " is not in a folder this program can read. Save it to a local folder and open it there.");
            return Task.CompletedTask;
        }
        return OpenFirstAsync(items.Select(i => i.TryGetLocalPath() ?? i.Name).ToList());
    }

    private async Task OpenFirstAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count > 1)
            ViewModel.Tell($"Opening only the first of {paths.Count} files: {Path.GetFileName(paths[0])}");
        if (paths.Count > 0)
            await ViewModel.OpenAsync(paths[0]);
    }
}
