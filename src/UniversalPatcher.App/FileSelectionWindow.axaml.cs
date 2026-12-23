using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;

namespace UniversalPatcher.App;

/// <summary>Choose files of a folder by ticking them.</summary>
public sealed partial class FileSelectionWindow : Window
{
    private readonly WindowPlacement placement;
    public FileSelection Selection { get; } = new();
    internal IStorageProvider Storage { get; set; }

    public FileSelectionWindow() : this("OK") { }

    public FileSelectionWindow(string okText)
    {
        DataContext = Selection;
        InitializeComponent();
        OkButton.Content = okText;
        Storage = StorageProvider;
        UpatcherSettings settings = Upatcher.AppSettings;
        placement = new WindowPlacement(this, settings.FileSelectionWindowSize, settings.FileSelectionWindowLocation, settings.FileSelectionWindowState);
    }

    /// <returns>The ticked files, or null when cancelled.</returns>
    public static async Task<IReadOnlyList<string>?> AskAsync(Window owner, string okText)
    {
        var window = new FileSelectionWindow(okText);
        _ = window.Selection.LoadAsync(Helpers.GetLastFolder(Helpers.BinFilter));
        if (!await window.ShowDialog<bool>(owner))
            return null;
        Helpers.SetLastFolder(Helpers.BinFilter, window.Selection.Folder);
        return window.Selection.Checked;
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var picked = await FilePicker.PickAsync(Storage, new FilePickRequest { Mode = FilePickMode.Folder, Title = "Select folder", InitialFolder = Selection.Folder });
            if (picked.Count > 0)
                await Selection.LoadAsync(picked[0]);
        }
        catch (IOException ex)
        {
            Selection.Status = ex.Message;
        }
    }

    private async void OnFolderKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        await Selection.LoadAsync(Selection.Folder);
    }

    /// <summary>The space bar ticks the selected rows, or unticks them when all of them are ticked.</summary>
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space)
            return;
        e.Handled = true;
        var rows = FileGrid.SelectedItems.OfType<FileItem>().ToList();
        bool tick = rows.Any(r => !r.IsChecked);
        foreach (FileItem row in rows)
            row.IsChecked = tick;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || !Upatcher.AppSettings.MainWindowPersistence)
            return;
        string problem = StoredSettings.Change(s =>
            (s.FileSelectionWindowSize, s.FileSelectionWindowLocation, s.FileSelectionWindowState) = (placement.Size, placement.Place, placement.State));
        if (problem != "")
            Helpers.LoggerBold(problem);
    }
}
