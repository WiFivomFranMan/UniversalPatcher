using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>The log and the debug text of the main window: on screen, in files, searched, edited, and with another font.</summary>
[Collection(EngineCollection.Name)]
public sealed class LogTests(EngineFixture engine) : WindowTest(engine), IDisposable
{
    private readonly List<string> targets = [];

    public void Dispose()
    {
        targets.ForEach(File.Delete);
        foreach (string file in LogFiles())
            File.Delete(file);
        File.Delete(SettingsFile);
    }

    private string[] LogFiles() => Directory.GetFiles(Path.Combine(Engine.DataFolder, "Log"), "universalpatcher_*.rtf");
    private string Stored(string setting) => XDocument.Load(SettingsFile).Root!.Element(setting)!.Value;
    private string Target(string name)
    {
        string path = Path.Combine(Engine.DataFolder, name);
        targets.Add(path);
        return path;
    }

    private static List<RtfParagraph> Rtf(string file) => RtfText.Read(File.ReadAllText(file, Encoding.Latin1));

    private static async Task Press(MainWindow window, string button)
    {
        Click(window, Find<Button>(window, button));
        await Until(() => !window.ViewModel.IsBusy, button + " is done", () => window.ViewModel.Status);
    }

    private static void Log(params (string Text, bool Bold)[] pieces)
    {
        foreach (var (text, bold) in pieces)
            if (bold)
                Helpers.LoggerBold(text, false);
            else
                Helpers.Logger(text, false);
        Dispatcher.UIThread.RunJobs();
    }

    // ---------------------------------------------------------------- log

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.chkLogtodisplay.CheckedChanged")]
    [Trait("Parity", "action:FrmPatcher.chkLogtoFile.CheckedChanged")]
    [Trait("Parity", "action:FrmPatcher.this.FormClosing")]
    [Trait("Parity", "format:ext/rtf")]
    public async Task Log_goes_to_the_screen_and_to_a_file()
    {
        MainWindow window = await ShowAsync();
        CheckBox display = Find<CheckBox>(window, "LogToDisplayBox"), toFile = Find<CheckBox>(window, "LogToFileBox");
        Assert.Equal((true, false), (display.IsChecked, toFile.IsChecked));
        Click(window, toFile);
        string file = Assert.Single(LogFiles());
        Assert.Equal("Logging to file: " + file, LogOf(window)[^2]);

        Log((@"C:\bins\{new}\", false), ("Fahrgestellnummer für č ", true), ("done\r\n", false));
        // What the program itself says starts on a line of its own there too.
        Log(("unfinished", false));
        window.ViewModel.Tell("a message");
        Click(window, display);
        Log(("only in the file\n", false));
        // Everything is there while the file is still open, so a crash cannot take it away.
        using (var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            Assert.Contains("only in the file", reader.ReadToEnd());
        Click(window, display);
        Click(window, toFile);
        Assert.Equal((true, false), (display.IsChecked, toFile.IsChecked));
        Assert.Equal(["unfinished", "a message", "Logfile closed", ""], LogOf(window)[^4..]);
        Log(("after that\n", false));

        var lines = Rtf(file);
        Assert.Equal(["Logging to file: " + file, @"C:\bins\{new}\Fahrgestellnummer für č done", "unfinished", "a message", "only in the file", ""], lines.Select(l => l.Text));
        Assert.Equal(["Fahrgestellnummer für č ", "a message"], lines.SelectMany(l => l.Runs).Where(r => r.Bold && r.Text.Trim() != "").Select(r => r.Text));

        // A second one in the same minute gets another name, and closing the window completes the file.
        Click(window, toFile);
        string second = Assert.Single(LogFiles().Except([file]));
        window.Close();
        Assert.EndsWith(RtfText.Footer, File.ReadAllText(second));
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.chkLogtoFile.CheckedChanged")]
    public async Task Missing_log_folder_is_reported()
    {
        MainWindow window = await ShowAsync();
        string folder = Path.Combine(Engine.DataFolder, "Log"), away = folder + "-away";
        Directory.Move(folder, away);
        try
        {
            Click(window, Find<CheckBox>(window, "LogToFileBox"));
            Assert.StartsWith("The log file could not be created: ", Text(window, "StatusText"));
            Assert.False(Find<CheckBox>(window, "LogToFileBox").IsChecked);
        }
        finally
        {
            Directory.Move(away, folder);
        }
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.chkLogtoFile.CheckedChanged")]
    public async Task Log_file_that_cannot_be_written_any_more_is_switched_off()
    {
        MainWindow window = await ShowAsync();
        CheckBox toFile = Find<CheckBox>(window, "LogToFileBox");
        var disk = new FullDisk();
        var usual = RtfLogFile.Open;
        RtfLogFile.Open = _ => disk;
        try
        {
            Click(window, toFile);
            Log(("fine\n", false));
            Assert.True(toFile.IsChecked);
            disk.IsFull = true;
            Log(("not in the file\n", false));
            Assert.False(toFile.IsChecked);
            Log(("later\n", false));
            Assert.Equal(["fine", "not in the file", "The log file could not be completed: The disk is full.", "later", ""], LogOf(window)[^5..]);
        }
        finally
        {
            RtfLogFile.Open = usual;
        }
        window.Close();
    }

    private sealed class FullDisk : MemoryStream
    {
        public bool IsFull;
        // The other overload ends up here too.
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (IsFull)
                throw new IOException("The disk is full.");
            base.Write(buffer, offset, count);
        }
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.btnSaveFileInfo.Click")]
    [Trait("Parity", "format:filter/RtfFilter")]
    [Trait("Parity", "format:ext/rtf")]
    public async Task Log_is_saved_with_its_bold_parts()
    {
        MainWindow window = await ShowAsync();
        Upatcher.AppSettings.PatcherLogFont = new SerializableFont("Courier New;11;Regular");
        Log(("plain ", false), (@"bold {1}\", true), (" plain\n", false), ("last line", false));
        string target = Target("log.rtf"), text = Target("log.txt");
        window.Storage = FakeStorage.With(_ => [target], out FakeStorage picker);
        await Press(window, "SaveLogButton");
        var asked = Assert.IsType<Avalonia.Platform.Storage.FilePickerSaveOptions>(picker.Asked);
        Assert.Equal(("rtf", "RTF files (*.rtf)"), (asked.DefaultExtension, asked.FileTypeChoices![0].Name));
        Assert.Equal("Saved log.rtf.", Text(window, "StatusText"));
        var lines = Rtf(target);
        Assert.Equal(LogOf(window), lines.Select(l => l.Text));
        Assert.Equal([("plain ", false), (@"bold {1}\", true), (" plain", false)], lines[^2].Runs.Select(r => (r.Text, r.Bold)));
        Assert.Contains("Courier New", File.ReadAllText(target));
        Assert.Equal(11, lines[^1].Runs[0].Size);

        // "All files" with another name gives the plain text.
        window.Storage = FakeStorage.With(_ => [text]);
        await Press(window, "SaveLogButton");
        Assert.Equal(string.Join("\r\n", LogOf(window)), File.ReadAllText(text));
        window.Storage = FakeStorage.With(_ => []);
        await Press(window, "SaveLogButton");
        Assert.Equal("Saved log.txt.", Text(window, "StatusText"));
        window.Close();
    }

    // ---------------------------------------------------------------- search

    [AvaloniaTheory]
    [Trait("Parity", "form:frmSearchText")]
    [Trait("Parity", "action:FrmPatcher.btnSearch.Click")]
    [Trait("Parity", "action:FrmPatcher.btnDebugSearch.Click")]
    [Trait("Parity", "action:frmSearchText.btnSearchNext.Click")]
    [Trait("Parity", "action:frmSearchText.btnSearchPrev.Click")]
    [Trait("Parity", "action:frmSearchText.txtSearch.TextChanged")]
    [Trait("Parity", "action:frmSearchText.this.FormClosing>frmSearchText_UnLoad")]
    [Trait("Parity", "method:frmSearchText.FindAll(RichTextBox,string,int)")]
    [Trait("Parity", "method:frmSearchText.HighlightAll(RichTextBox,Color,List<int>,int)")]
    [Trait("Parity", "method:frmSearchText.InitMe(RichTextBox)")]
    [Trait("Parity", "method:frmSearchText.SearchAll()")]
    [Trait("Parity", "method:frmSearchText.btnSearchAll_Click(object,EventArgs)")]
    [Trait("Parity", "method:frmSearchText.clearHighlights(RichTextBox)")]
    [Trait("Parity", "method:frmSearchText.ctor()")]
    [InlineData("LogTab", "LogText", "SearchLogButton")]
    [InlineData("DebugTab", "DebugText", "SearchDebugButton")]
    public async Task Text_is_searched_in_both_directions_with_every_hit_marked(string tab, string view, string button)
    {
        MainWindow window = await ShowAsync();
        Click(window, Find<TabItem>(window, tab));
        var log = Find<LogView>(window, view);
        log.Document.Text = "";
        log.Append([new LogPiece("needle one\nhay\n"), new LogPiece("Needle two\nhay needle\n", true)]);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Dispose();
        log.CaretOffset = 0;
        int[] hits = [0, 15, 30];

        Click(window, Find<Button>(window, button));
        Dispatcher.UIThread.RunJobs();
        Assert.True(log.SearchPanel.IsOpened);
        // The keyboard is in the search box already.
        window.KeyTextInput("needle");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("needle", log.SearchPanel.SearchPattern);
        int[] places = [.. hits.Select(h => Marked(window, log, h)), Marked(window, log, 11)];
        Assert.Equal([1, 1, 1, 0], places);
        // Black letters can only be read on a light mark.
        Color mark = Behind(window, log, 15, 3);
        Assert.True(mark.R + mark.G + mark.B > 500, mark.ToString());
        Screenshot(window, "search-" + view.ToLowerInvariant());

        var visited = new List<int>();
        void Go(PhysicalKey key, RawInputModifiers more = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, more);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("needle", log.SelectedText, ignoreCase: true);
            visited.Add(log.SelectionStart);
            Assert.Contains($"{Array.IndexOf(hits, log.SelectionStart) + 1} of 3", log.SearchPanel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        }
        for (int i = 0; i < 3; i++)
            Go(PhysicalKey.F3);
        int last = visited[^1];
        Assert.Equal(hits, visited.Order());
        Go(PhysicalKey.F3, RawInputModifiers.Shift);
        Go(PhysicalKey.F3, RawInputModifiers.Shift);
        Assert.Equal(hits, visited[^3..].Order());
        Assert.NotEqual(last, visited[^2]);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(log.SearchPanel.IsClosed);
        log.Select(0, 0);
        Assert.Equal([0, 0, 0], hits.Select(h => Marked(window, log, h)));
        window.Close();
    }

    /// <summary>1 when the background behind this character is not the one of the text around it.</summary>
    private static int Marked(MainWindow window, LogView log, int offset) => Behind(window, log, offset, 3) == Behind(window, log, offset, 250) ? 0 : 1;

    /// <summary>The colour near the top edge of a line, where the letters do not reach.</summary>
    /// <param name="right">How far to the right of this character.</param>
    private static Color Behind(MainWindow window, LogView log, int offset, double right)
    {
        using var frame = window.CaptureRenderedFrame()!;
        var view = log.TextArea.TextView;
        var place = log.Document.GetLocation(offset);
        var line = view.GetOrConstructVisualLine(log.Document.GetLineByNumber(place.Line));
        double left = line.GetVisualPosition(place.Column - 1, AvaloniaEdit.Rendering.VisualYPosition.LineTop).X;
        Point point = view.TranslatePoint(new Point(left + right, line.VisualTop - view.ScrollOffset.Y + 2), window)!.Value;
        return Pixel(frame, (int)point.X, (int)point.Y);
    }

    private static Color Pixel(Avalonia.Media.Imaging.WriteableBitmap frame, int x, int y)
    {
        using var data = frame.Lock();
        int value = System.Runtime.InteropServices.Marshal.ReadInt32(data.Address, y * data.RowBytes + x * 4);
        return Color.FromUInt32((uint)value);
    }

    // ---------------------------------------------------------------- right mouse button

    [AvaloniaTheory]
    [Trait("Parity", "engine:UniversalPatcher.ExtensionMethods")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().cms.Opening>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiUndo.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiRedo.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiCut.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiCopy.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiPaste.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiDelete.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiSelectAll.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiSavefile.Click>lambda")]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiSearch.Click>lambda")]
    [InlineData("LogTab", "LogText")]
    [InlineData("DebugTab", "DebugText")]
    public async Task Context_menu_edits_saves_and_searches(string tab, string view)
    {
        MainWindow window = await ShowAsync();
        Click(window, Find<TabItem>(window, tab));
        var log = Find<LogView>(window, view);
        await window.Clipboard!.ClearAsync();
        log.Document.Text = "";
        log.Document.UndoStack.ClearAll();
        Assert.Equal(["_Font…", "_Save…", "S_earch…"], await Enabled(window, log));

        log.Append([new LogPiece("one two three")]);
        log.Select(4, 3);
        Assert.Equal(["Cu_t", "_Copy", "_Delete", "Select _all", "_Font…", "_Save…", "S_earch…"], await Enabled(window, log));
        await Choose(window, log, "_Copy");
        Assert.Equal(("one two three", "two"), (log.Text, await window.Clipboard!.TryGetTextAsync()));
        await Choose(window, log, "Cu_t");
        Assert.Equal("one  three", log.Text);
        log.CaretOffset = 0;
        Assert.Equal(["_Undo", "_Paste", "Select _all", "_Font…", "_Save…", "S_earch…"], await Enabled(window, log));
        await Choose(window, log, "_Paste");
        Assert.Equal("twoone  three", log.Text);
        await Choose(window, log, "_Undo");
        Assert.Equal("one  three", log.Text);
        await Choose(window, log, "_Redo");
        Assert.Equal("twoone  three", log.Text);
        log.Select(0, 3);
        await Choose(window, log, "_Delete");
        Assert.Equal("one  three", log.Text);
        await Choose(window, log, "Select _all");
        Assert.Equal("one  three", log.SelectedText);
        Assert.DoesNotContain("Select _all", await Enabled(window, log));

        string target = Target("menu.rtf");
        window.Storage = FakeStorage.With(_ => [target]);
        await Choose(window, log, "_Save…");
        await Until(() => Text(window, "StatusText") == "Saved menu.rtf.", "it is saved");
        Assert.Equal("one  three", Assert.Single(Rtf(target)).Text);
        await Choose(window, log, "S_earch…");
        Assert.True(log.SearchPanel.IsOpened);
        window.Close();
    }

    private static async Task<ContextMenu> OpenMenu(MainWindow window, LogView log)
    {
        window.UpdateLayout();
        Point centre = log.TranslatePoint(new Point(log.Bounds.Width / 2, log.Bounds.Height - 12), window)!.Value;
        window.MouseDown(centre, MouseButton.Right);
        window.MouseUp(centre, MouseButton.Right);
        ContextMenu menu = log.ContextMenu!;
        await Until(() => menu.IsOpen, "the menu opens");
        await Task.Delay(1);    // The clipboard answers a little later.
        Dispatcher.UIThread.RunJobs();
        return menu;
    }

    private static async Task<string[]> Enabled(MainWindow window, LogView log)
    {
        ContextMenu menu = await OpenMenu(window, log);
        string[] names = menu.Items.OfType<MenuItem>().Where(i => i.IsEnabled).Select(i => (string)i.Header!).ToArray();
        menu.Close();
        Dispatcher.UIThread.RunJobs();
        return names;
    }

    private static async Task Choose(MainWindow window, LogView log, string name)
    {
        ContextMenu menu = await OpenMenu(window, log);
        MenuItem item = menu.Items.OfType<MenuItem>().Single(i => (string)i.Header! == name);
        Assert.True(item.IsEffectivelyEnabled, name + " is switched off");
        Click(TopLevel.GetTopLevel(item)!, item);
        Assert.False(menu.IsOpen);
    }

    [AvaloniaTheory]
    [Trait("Parity", "action:ExtensionMethods.EnableContextMenu().tsmiFont.Click>lambda")]
    [Trait("Parity", "method:FrmPatcher.fontToolStripMenuItem_Click(object,EventArgs)")]
    [Trait("Parity", "method:FrmPatcher.fontToolStripMenuItem1_Click(object,EventArgs)")]
    [Trait("Parity", "setting:PatcherLogFont")]
    [Trait("Parity", "setting:DebugFont")]
    [Trait("Parity", "engine:UniversalPatcher.SerializableFont")]
    [InlineData("LogTab", "LogText", "PatcherLogFont", "DebugFont")]
    [InlineData("DebugTab", "DebugText", "DebugFont", "PatcherLogFont")]
    public async Task Each_text_has_a_font_of_its_own(string tab, string view, string setting, string other)
    {
        MainWindow window = await ShowAsync();
        Click(window, Find<TabItem>(window, tab));
        var log = Find<LogView>(window, view);
        double standard = log.FontSize;
        log.Append([new LogPiece("some text\n"), new LogPiece("bold", true)]);
        await Choose(window, log, "_Font…");
        await Until(() => window.OwnedWindows.Count == 1, "the fonts are shown");
        var dialog = Assert.IsType<FontDialog>(window.OwnedWindows[0]);
        Find<NumericUpDown>(dialog, "SizeBox").Value = 18;
        Click(dialog, Find<CheckBox>(dialog, "ItalicBox"));
        Click(dialog, Find<CheckBox>(dialog, "UnderlineBox"));
        Click(dialog, Find<Button>(dialog, "OkButton"));
        await Until(() => window.OwnedWindows.Count == 0, "the fonts close");
        Assert.Equal("", Upatcher.LoadSettings());
        SerializableFont Font(string name) => (SerializableFont)typeof(UpatcherSettings).GetProperty(name)!.GetValue(Upatcher.AppSettings)!;
        Assert.Equal((18f, System.Drawing.FontStyle.Italic | System.Drawing.FontStyle.Underline), (Font(setting).Size, Font(setting).Style));
        Assert.Equal(new UpatcherSettings().DebugFont.ToString(), Font(other).ToString());
        void Looks()
        {
            Assert.Equal((24, FontStyle.Italic), (log.FontSize, log.FontStyle));
            window.CaptureRenderedFrame()?.Dispose();
            var line = log.TextArea.TextView.GetOrConstructVisualLine(log.Document.GetLineByNumber(1));
            Assert.All(line.Elements, e => Assert.Equal(TextDecorations.Underline, e.TextRunProperties.TextDecorations));
            Assert.Equal((standard, null), (window.FindControl<LogView>(view == "LogText" ? "DebugText" : "LogText")!.FontSize, window.FindControl<LogView>(view == "LogText" ? "DebugText" : "LogText")!.Decorations));
        }
        Looks();
        window.Close();

        // It is there again the next time.
        window = await ShowAsync();
        Click(window, Find<TabItem>(window, tab));
        log = Find<LogView>(window, view);
        log.Document.Text = "";
        log.Append([new LogPiece("some text\n")]);
        Dispatcher.UIThread.RunJobs();
        Looks();
        window.Close();
    }

    // ---------------------------------------------------------------- debug text

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.chkDebug.CheckedChanged")]
    [Trait("Parity", "action:FrmPatcher.timerDebug.Tick")]
    [Trait("Parity", "action:FrmPatcher.btnSaveDebug.Click")]
    [Trait("Parity", "control:FrmPatcher.txtDebug")]
    [Trait("Parity", "setting:DebugOn")]
    [Trait("Parity", "engine:UniversalPatcher.RichTextBoxTraceListener")]
    public async Task Debug_text_is_shown_while_it_is_switched_on()
    {
        MainWindow window = await ShowAsync();
        Click(window, Find<TabItem>(window, "DebugTab"));
        var view = Find<LogView>(window, "DebugText");
        Trace.WriteLine("nobody listens");
        Click(window, Find<CheckBox>(window, "DebugToScreenBox"));
        Assert.Equal("true", Stored("DebugOn"));
        Trace.WriteLine("first");
        Trace.Write("second");
        await Until(() => view.Text.Contains("second"), "the text is shown");
        Assert.Matches(@"^\[\d\d:\d\d:\d\d\.\d{3}\] first\nsecond$", view.Document.Text);

        // The engine really says something about its work.
        using OpenedBin opened = Engine.OpenSynthetic("e38-good");
        await window.ViewModel.OpenAsync(opened.Path);
        await Until(() => view.Document.LineCount > 5, "the engine's text is shown");
        string target = Target("debug.rtf");
        window.Storage = FakeStorage.With(_ => [target]);
        Click(window, Find<CheckBox>(window, "DebugToScreenBox"));
        Assert.Equal("false", Stored("DebugOn"));
        await Task.Delay(300);
        string all = view.Document.Text;
        Trace.WriteLine("not any more");
        await Press(window, "SaveDebugButton");
        Assert.Equal(all, string.Join("\n", Rtf(target).Select(l => l.Text)));
        window.Close();

        // Switched on, it is so again the next time.
        Upatcher.AppSettings.DebugOn = true;
        window = await ShowAsync();
        Click(window, Find<TabItem>(window, "DebugTab"));
        Assert.True(Find<CheckBox>(window, "DebugToScreenBox").IsChecked);
        await Until(() => Find<LogView>(window, "DebugText").Document.TextLength > 0, "the text of the start is shown");
        window.Close();
        int listeners = Trace.Listeners.Count;
        Trace.WriteLine("nobody listens");
        Assert.DoesNotContain(Trace.Listeners.Cast<TraceListener>(), l => l is DebugListener);
        Assert.Equal(listeners, Trace.Listeners.Count);
    }

    [AvaloniaTheory]
    [Trait("Parity", "action:FrmPatcher.chkDebugToLogfile.CheckedChanged")]
    [Trait("Parity", "action:FrmPatcher.createDebugLogToolStripMenuItem.Click")]
    [Trait("Parity", "format:filter/DebuglogFilter")]
    [Trait("Parity", "engine:UniversalPatcher.FileTraceListener")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Debug_text_goes_to_a_file_of_its_own(bool fromMenu)
    {
        MainWindow window = await ShowAsync();
        Click(window, Find<TabItem>(window, "DebugTab"));
        async Task Switch()
        {
            if (fromMenu)
                ClickMenu(window, "HelpMenu", "DebugLogItem");
            else
                Click(window, Find<CheckBox>(window, "DebugToFileBox"));
            await Until(() => !window.ViewModel.IsBusy, "the switch works");
        }
        bool[] On() => [Find<CheckBox>(window, "DebugToFileBox").IsChecked == true, MenuItemOf(window, "DebugLogItem").IsChecked];

        window.Storage = FakeStorage.With(_ => []);
        await Switch();
        Assert.Equal([false, false], On());
        string target = Target("debug.txt");
        window.Storage = FakeStorage.With(_ => [target], out FakeStorage picker);
        await Switch();
        Assert.Equal([true, true], On());
        var asked = Assert.IsType<Avalonia.Platform.Storage.FilePickerSaveOptions>(picker.Asked);
        Assert.Equal(("txt", "Debug log files (*.txt)"), (asked.DefaultExtension, asked.FileTypeChoices![0].Name));
        Trace.WriteLine("to the file");
        Assert.Equal("", Find<LogView>(window, "DebugText").Document.Text);
        // As with the log, a crash cannot take it away.
        using (var reader = new StreamReader(new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            Assert.EndsWith("] to the file\r\n", reader.ReadToEnd());
        await Switch();
        Assert.Equal([false, false], On());
        Trace.WriteLine("not any more");
        string[] written = File.ReadAllText(target).Split("\r\n");
        Assert.All(written[..^1], l => Assert.Matches(@"^\[\d\d:\d\d:\d\d\.\d{3}\] ", l));
        Assert.Contains(written, l => l.EndsWith("] to the file"));
        Assert.DoesNotContain(written, l => l.Contains("not any more"));
        Assert.Equal(["Creating debug logfile: " + target, "Closing debug logfile: " + target], LogOf(window).Where(l => l.Contains("debug logfile")));

        // Closing the window closes the file.
        await Switch();
        window.Close();
        File.Delete(target);
    }
}
