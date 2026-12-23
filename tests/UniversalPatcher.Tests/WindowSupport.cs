using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>Drives the real window, drawn off-screen, and keeps screenshots in artifacts/screenshots.</summary>
public abstract class WindowTest
{
    protected EngineFixture Engine { get; }

    /// <summary>Every test starts with the standard settings, but with all functions on screen, and without windows that remember their last size or ask before they close.</summary>
    protected WindowTest(EngineFixture engine)
    {
        Engine = engine;
        Upatcher.AppSettings = new UpatcherSettings { WorkingMode = 2, MainWindowPersistence = false, ConfirmProgramExit = false, SplashShowTime = 0 };
        File.Delete(SettingsFile);
    }

    protected string SettingsFile => Path.Combine(Engine.DataFolder, "universalpatcher.xml");

    protected async Task<MainWindow> ShowAsync(string? file = null)
    {
        var window = new MainWindow();
        window.Show();
        await window.ViewModel.InitializeAsync(() => Engine.DataFolder);
        Assert.Equal("Ready", Text(window, "StatusText"));
        if (file != null)
            await window.ViewModel.OpenAsync(file);
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    protected static void Screenshot(Window window, string name)
    {
        string folder = Path.Combine(Repo.Root, "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    protected static T Find<T>(Window window, string name) where T : Avalonia.Controls.Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    protected static string Text(Window window, string name) => Find<TextBlock>(window, name).Text ?? "";
    /// <summary>The lines of the log, also while another tab is open. Lines on their way to the window are shown first, as they let clicks go before them.</summary>
    protected static string[] LogOf(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        return window.FindControl<LogView>("LogText")!.Document.Text.Split('\n');
    }

    /// <summary>The lines of the log which can be seen, from top to bottom.</summary>
    protected static string[] VisibleLog(Window window)
    {
        var log = Find<LogView>(window, "LogText");
        window.CaptureRenderedFrame()?.Dispose();
        var view = log.TextArea.TextView;
        return view.VisualLines.Where(l => l.VisualTop >= view.ScrollOffset.Y - 1 && l.VisualTop + l.Height <= view.ScrollOffset.Y + view.Bounds.Height + 1)
            .Select(l => log.Document.GetText(l.FirstDocumentLine)).ToArray();
    }

    /// <summary>What one cell of the segment list shows, found by its column's title.</summary>
    protected static TextBlock Cell(DataGrid grid, SegmentRow row, string header)
    {
        var column = grid.Columns.Single(c => (string)c.Header == header);
        grid.ScrollIntoView(row, column);
        Dispatcher.UIThread.RunJobs();
        var content = column.GetCellContent(row)!;
        return content as TextBlock ?? content.GetVisualDescendants().OfType<TextBlock>().Single();
    }

    protected static void Click(TopLevel window, Visual target, int times = 1)
    {
        Point centre = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        for (; times > 0; times--)
        {
            window.MouseDown(centre, MouseButton.Left);
            if (window.IsVisible)   // A double click counts from the second press, which can close the window.
                window.MouseUp(centre, MouseButton.Left);
        }
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Lets the window work until something is true, as handlers cannot be awaited from outside.</summary>
    protected static async Task Until(Func<bool> done, string what, Func<string>? now = null)
    {
        int looks = 0;  // Few looks mean that the computer or the window stood still.
        for (var end = DateTime.UtcNow.AddSeconds(20); !done(); looks++, await Task.Delay(10))
            Assert.True(DateTime.UtcNow < end, $"Still waiting after {looks} looks: {what}. Now: {now?.Invoke()}");
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Opens a menu with the mouse and clicks one of its items.</summary>
    protected static void ClickMenu(Window window, string menu, string item)
    {
        var top = Find<MenuItem>(window, menu);
        if (!top.IsSubMenuOpen)
            Click(window, top);
        MenuItem target = MenuItemOf(window, item);
        Assert.True(target.IsEffectivelyEnabled, item + " is switched off");
        Click(TopLevel.GetTopLevel(target)!, target);
        top.Close();
        Dispatcher.UIThread.RunJobs();
    }

    protected static void ClickMode(MainWindow window, string item)
    {
        var settings = Find<MenuItem>(window, "SettingsMenu");
        Click(window, settings);
        MenuItem mode = MenuItemOf(window, "ModeItem"), target = MenuItemOf(window, item);
        Click(TopLevel.GetTopLevel(mode)!, mode);
        Click(TopLevel.GetTopLevel(target)!, target);
        settings.Close();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Menu items are not among the window's controls while their menu is closed.</summary>
    protected static MenuItem MenuItemOf(Window window, string name) => window.FindControl<MenuItem>(name)!;

    protected static void Shortcut(Window window, PhysicalKey key, RawInputModifiers more = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, more | (OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits for the question on top of the window and clicks an answer. Null closes it.</summary>
    protected static async Task<string> Answer(Window window, string? click)
    {
        await Until(() => window.OwnedWindows.Count == 1, "a question appears");
        Window dialog = window.OwnedWindows[0];
        string text = string.Join(" ", dialog.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == null && t.FindAncestorOfType<Avalonia.Controls.Button>() == null).Select(t => t.Text));
        if (click == null)
            dialog.Close();
        else
            Click(dialog, dialog.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Single(b => Equals(b.Content, click)));
        await Until(() => window.OwnedWindows.Count == 0, "the question closes");
        return text;
    }

    /// <summary>Closes a window with unsaved changes and leaves the file as it is.</summary>
    protected static async Task CloseWithoutSaving(Window window)
    {
        window.Close();
        Assert.Contains("Save them now?", await Answer(window, "No"));
        await Until(() => !window.IsVisible, "the window closes");
    }

    protected static string CopyOf(string file, string name)
    {
        string copy = Path.Combine(Path.GetDirectoryName(file)!, name);
        File.Copy(file, copy, true);
        return copy;
    }
}

/// <summary>What a file picker or another program hands over. Avalonia does not let other code implement this interface directly.</summary>
public class FakeFile : DispatchProxy
{
    private Uri uri = null!;
    public static IStorageFile At(string pathOrUri) => At<IStorageFile>(pathOrUri);
    public static T At<T>(string pathOrUri) where T : class, IStorageItem
    {
        var file = Create<T, FakeFile>();
        ((FakeFile)(object)file).uri = new Uri(pathOrUri);
        return file;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
    {
        "get_Path" => uri,
        "get_Name" => Uri.UnescapeDataString(uri.Segments[^1]),
        "Dispose" => null,
        _ => throw new NotSupportedException(method.Name)
    };
}

/// <summary>Stands in for the system's file windows: answers with the given paths, or not at all when there are none.</summary>
public class FakeStorage : DispatchProxy
{
    private Func<object, string[]> answer = null!;
    public object? Asked { get; private set; }

    public static IStorageProvider With(Func<object, string[]> answer) => With(answer, out _);
    public static IStorageProvider With(Func<object, string[]> answer, out FakeStorage control)
    {
        var storage = Create<IStorageProvider, FakeStorage>();
        control = (FakeStorage)(object)storage;
        control.answer = answer;
        return storage;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "TryGetFolderFromPathAsync":
                return Task.FromResult<IStorageFolder?>(FakeFile.At<IStorageFolder>(((Uri)args![0]!).ToString()));
            case "OpenFilePickerAsync":
                return Task.FromResult<IReadOnlyList<IStorageFile>>(Paths().Select(FakeFile.At).ToList());
            case "OpenFolderPickerAsync":
                return Task.FromResult<IReadOnlyList<IStorageFolder>>(Paths().Select(FakeFile.At<IStorageFolder>).ToList());
            case "SaveFilePickerAsync":
                return Task.FromResult(Paths().Select(FakeFile.At).FirstOrDefault());
            default:
                throw new NotSupportedException(method.Name);
        }
        string[] Paths()
        {
            Asked = args![0]!;
            return answer(Asked);
        }
    }
}
