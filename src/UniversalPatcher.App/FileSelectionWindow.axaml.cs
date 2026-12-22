using System.Windows.Forms;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;

namespace UniversalPatcher.App;

/// <summary>Choose files of a folder by ticking them.</summary>
public sealed partial class FileSelectionWindow : Window
{
    private Avalonia.Size normalSize;
    private PixelPoint normalPosition;
    public FileSelection Selection { get; } = new();
    internal IStorageProvider Storage { get; set; }

    public FileSelectionWindow() : this("OK") { }

    public FileSelectionWindow(string okText)
    {
        DataContext = Selection;
        InitializeComponent();
        OkButton.Content = okText;
        Storage = StorageProvider;
        RestoreWindow();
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

    // ---------------------------------------------------------------- the size and place of the last time

    private void RestoreWindow()
    {
        UpatcherSettings settings = Upatcher.AppSettings;
        if (settings is { MainWindowPersistence: true, FileSelectionWindowSize: { Width: > 0, Height: > 0 } size })
        {
            (Width, Height) = (size.Width, size.Height);
            var place = new PixelPoint(settings.FileSelectionWindowLocation.X, settings.FileSelectionWindowLocation.Y);
            // The screen it was on may be gone.
            if (Screens.All.Any(s => s.WorkingArea.Contains(place)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = place;
            }
            if (settings.FileSelectionWindowState == FormWindowState.Maximized)
                WindowState = WindowState.Maximized;
        }
        (normalSize, normalPosition) = (new Avalonia.Size(Width, Height), Position);
        Resized += (_, _) => RememberNormal();
        PositionChanged += (_, _) => RememberNormal();
    }

    private void RememberNormal()
    {
        if (WindowState == WindowState.Normal)
            (normalSize, normalPosition) = (ClientSize, Position);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        UpatcherSettings settings = Upatcher.AppSettings;
        if (e.Cancel || !settings.MainWindowPersistence)
            return;
        settings.FileSelectionWindowState = WindowState == WindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
        settings.FileSelectionWindowSize = new System.Drawing.Size((int)normalSize.Width, (int)normalSize.Height);
        settings.FileSelectionWindowLocation = new System.Drawing.Point(normalPosition.X, normalPosition.Y);
        try
        {
            settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Helpers.LoggerBold("The size of the window could not be stored: " + ex.Message);
        }
    }
}
