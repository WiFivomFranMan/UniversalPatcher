using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;
using Button = Avalonia.Controls.Button;
using CheckBox = Avalonia.Controls.CheckBox;
using Keys = System.Windows.Forms.Keys;
using ListBox = Avalonia.Controls.ListBox;
using TextBox = Avalonia.Controls.TextBox;

namespace UniversalPatcher.Tests;

/// <summary>About, credits, splash screen, the question for a text, and the lists to choose definition files from.</summary>
[Collection(EngineCollection.Name)]
public sealed class SmallWindowTests : WindowTest, IDisposable
{
    private readonly EngineFixture engine;
    private readonly Window owner = new() { Width = 1000, Height = 800 };
    private readonly Func<TopLevel, Uri, Task<bool>> launch = Links.Launch;
    private readonly List<string> opened = [];

    public SmallWindowTests(EngineFixture engine) : base(engine)
    {
        this.engine = engine;
        Links.Launch = (_, address) =>
        {
            opened.Add(address.AbsoluteUri);
            return Task.FromResult(true);
        };
    }

    public void Dispose()
    {
        Links.Launch = launch;
        (HostServices.ChooseDefinitions, HostServices.ChooseFile, HostServices.ModifierKeys) = (null, null, null);
        if (Directory.Exists(Own))
            Directory.Delete(Own, true);
    }

    /// <summary>A folder with files that are not part of the program.</summary>
    private string Own => Path.Combine(engine.DataFolder, "my files");
    private string OwnFile(string name, string text = "")
    {
        Directory.CreateDirectory(Own);
        File.WriteAllText(Path.Combine(Own, name), text);
        return Path.Combine(Own, name);
    }

    /// <summary>Starts what shows a window, and waits for the window.</summary>
    private async Task<(Window Dialog, Task<T> Answer)> Ask<T>(Func<Task<T>> ask)
    {
        if (!owner.IsVisible)
            owner.Show();
        Task<T> answer = ask();
        await Until(() => owner.OwnedWindows.Count == 1, "a window opens", () => answer.Exception?.Message ?? "");
        return (owner.OwnedWindows[0], answer);
    }

    private Task<(Window Dialog, Task<bool> Closed)> Open(Func<Task> show) => Ask(async () =>
    {
        await show();
        return true;
    });

    /// <summary>The answer of a window that should have closed by now. Waiting for it alone would never end when it did not.</summary>
    private static async Task<T> Result<T>(Task<T> answer)
    {
        await Until(() => answer.IsCompleted, "the window closes with an answer");
        return await answer;
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers more = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, more);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ScreenshotInBothThemes(Window window, string name)
    {
        Screenshot(window, name);
        window.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, name + "-dark");
        window.RequestedThemeVariant = ThemeVariant.Default;
    }

    // ---------------------------------------------------------------- about

    [AvaloniaFact]
    [Trait("Parity", "form:AboutBox1")]
    [Trait("Parity", "action:AboutBox1.button1.Click")]
    [Trait("Parity", "action:AboutBox1.tableLayoutPanel.Paint")]
    [Trait("Parity", "control:AboutBox1.textBoxDescription")]
    [Trait("Parity", "method:AboutBox1.ctor()")]
    [Trait("Parity", "method:AboutBox1.okButton_Click(object,EventArgs)")]
    [Trait("Parity", "method:AboutBox1.prop AssemblyCompany")]
    [Trait("Parity", "method:AboutBox1.prop AssemblyCopyright")]
    [Trait("Parity", "method:AboutBox1.prop AssemblyDescription")]
    [Trait("Parity", "method:AboutBox1.prop AssemblyProduct")]
    [Trait("Parity", "method:AboutBox1.prop AssemblyTitle")]
    [Trait("Parity", "method:AboutBox1.prop AssemblyVersion")]
    public async Task About_shows_the_texts_of_the_original_and_the_version_of_this_program()
    {
        string source = File.ReadAllText(Path.Combine(Repo.Root, "Source", "Properties", "AssemblyInfo.cs"));
        string Original(string attribute) => Regex.Match(source, $@"^\[assembly: Assembly{attribute}\(""(.*)""\)\]", RegexOptions.Multiline).Groups[1].Value.Replace(@" \r\n", "\n").Replace(@"\r\n", "\n");

        var (about, closed) = await Open(() => AboutWindow.ShowAsync(owner));
        Assert.Equal("About " + Original("Title"), about.Title);
        Assert.Equal(Original("Product"), Text(about, "ProductText"));
        Assert.Equal("Version 0.1.0", Text(about, "VersionText"));
        Assert.Equal(Original("Copyright"), Text(about, "CopyrightText"));
        Assert.Equal(Original("Company"), Text(about, "CompanyText"));
        string[] description = Find<SelectableTextBlock>(about, "DescriptionText").Text!.Split('\n');
        Assert.Equal("This is a preview of the new version for Windows, macOS and Linux.", description[2]);
        Assert.Equal(Original("Description").Split('\n'), description.Where((_, i) => i != 2));
        Assert.Equal(new PixelSize(318, 216), ((Bitmap)Find<Image>(about, "Picture").Source!).PixelSize);
        ScreenshotInBothThemes(about, "about");

        Assert.False(closed.IsCompleted);
        Click(about, Find<Button>(about, "OkButton"));
        await Result(closed);
        Assert.Empty(owner.OwnedWindows);

        foreach (PhysicalKey key in new[] { PhysicalKey.Escape, PhysicalKey.Enter })
        {
            (about, closed) = await Open(() => AboutWindow.ShowAsync(owner));
            Press(about, key);
            await Result(closed);
        }
        Assert.Empty(opened);
        owner.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "form:AboutBox1")]
    [Trait("Parity", "action:AboutBox1.btnHomePage.Click")]
    [Trait("Parity", "action:AboutBox1.btnDonate.Click")]
    [Trait("Parity", "action:AboutBox1.labelCompanyName.Click")]
    public async Task Links_open_the_pages_of_the_original()
    {
        string source = File.ReadAllText(Path.Combine(Repo.Root, "Source", "AboutBox1.cs"));
        var (about, closed) = await Open(() => AboutWindow.ShowAsync(owner));
        // In the original's order: company name, homepage, support.
        Click(about, Find<TextBlock>(about, "CompanyText"));
        Click(about, Find<Button>(about, "HomepageButton"));
        Click(about, Find<Button>(about, "SupportButton"));
        Assert.Equal(Regex.Matches(source, @"string url = ""(.*)"";").Select(m => m.Groups[1].Value), opened);
        Assert.Empty(about.OwnedWindows);
        about.Close();
        await Result(closed);
        owner.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_that_does_not_open_is_shown_so_that_it_can_be_copied(bool fails)
    {
        Links.Launch = (_, _) => fails ? throw new InvalidOperationException("No browser here.") : Task.FromResult(false);
        var (message, closed) = await Open(() => Links.OpenAsync(owner, Links.Support));
        var address = Find<TextBox>(message, "AddressBox");
        Assert.Equal(Links.Support, address.Text);
        Assert.Contains(message.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "This page could not be opened" + (fails ? " (No browser here)" : "")
            + ". You can copy its address and open it in your browser:");
        // Copying works right away.
        Assert.Equal((Links.Support, true), (address.SelectedText, address.IsFocused));
        Shortcut(message, PhysicalKey.C);
        Assert.Equal(Links.Support, await message.Clipboard!.TryGetTextAsync());
        Press(message, PhysicalKey.X);
        Assert.Equal(Links.Support, address.Text);
        if (fails)
            ScreenshotInBothThemes(message, "page-not-opened");
        Click(message, Find<Button>(message, "OkButton"));
        await Result(closed);
        owner.Close();
    }

    // ---------------------------------------------------------------- credits

    [AvaloniaFact]
    [Trait("Parity", "form:frmCredits")]
    [Trait("Parity", "action:frmCredits.this.Load>Credits_Load")]
    [Trait("Parity", "control:frmCredits.richCredits")]
    [Trait("Parity", "method:frmCredits.ctor()")]
    public async Task Credits_are_shown_with_their_formatting_and_can_be_selected()
    {
        var (credits, closed) = await Open(() => CreditsWindow.ShowAsync(owner));
        Assert.Equal("Credits", credits.Title);
        var blocks = Find<StackPanel>(credits, "CreditsText").Children.Cast<SelectableTextBlock>().ToList();
        Assert.Equal([TextAlignment.Center, TextAlignment.Left], blocks.Select(b => b.TextAlignment));
        var title = (Run)blocks[0].Inlines![0];
        Assert.Equal(("Thanks", 32.0, FontWeight.Bold), (title.Text, title.FontSize, title.FontWeight));
        var runs = blocks[1].Inlines!.Cast<Run>().Where(r => r.Text != "\n").ToList();
        Assert.Equal(("joukoy", FontWeight.Bold), (runs[0].Text, runs[0].FontWeight));
        Assert.Equal(("Trying to create program with limited skills and learning by doing", FontWeight.Normal), (runs[1].Text, runs[1].FontWeight));
        Assert.All(runs, r => Assert.Equal(11 * 96 / 72.0, r.FontSize));
        Assert.StartsWith("Thank you everybody", runs[^1].Text);
        ScreenshotInBothThemes(credits, "credits");

        // Selecting with the mouse goes over the ends of lines. The text stays where it is meanwhile, also when not all of it fits.
        credits.Height = 400;
        Dispatcher.UIThread.RunJobs();
        Point start = blocks[1].TranslatePoint(new Point(1, 5), credits)!.Value;
        credits.MouseDown(start, MouseButton.Left);
        credits.MouseMove(start + new Point(0, blocks[1].LineHeight * 2), RawInputModifiers.LeftMouseButton);
        credits.MouseUp(start + new Point(0, blocks[1].LineHeight * 2), MouseButton.Left);
        Assert.Equal("joukoy\nTrying to create program with limited skills and learning by doing\n", blocks[1].SelectedText);
        Shortcut(credits, PhysicalKey.C);
        Assert.Equal(blocks[1].SelectedText, await credits.Clipboard!.TryGetTextAsync());

        // All of it can be reached in a small window.
        (credits.Width, credits.Height) = (credits.MinWidth, credits.MinHeight);
        Dispatcher.UIThread.RunJobs();
        var scroll = Find<ScrollViewer>(credits, "CreditsScroll");
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height && scroll.Extent.Width <= scroll.Viewport.Width, scroll.Extent + " in " + scroll.Viewport);
        Assert.True(Find<Button>(credits, "CloseButton").IsEffectivelyVisible);
        Screenshot(credits, "credits-small");
        Press(credits, PhysicalKey.Escape);
        await Result(closed);
        owner.Close();
    }

    [AvaloniaFact]
    public async Task Credits_that_cannot_be_read_are_reported_to_the_caller()
    {
        owner.Show();
        string usual = CreditsWindow.FileName;
        async Task<string> Failure(string file)
        {
            CreditsWindow.FileName = file;
            try
            {
                return (await Assert.ThrowsAsync<IOException>(() => CreditsWindow.ShowAsync(owner))).Message;
            }
            finally
            {
                CreditsWindow.FileName = usual;
            }
        }
        Assert.Equal($"The credits cannot be shown, because Credits.rtf could not be read. It is missing in {Own}.", await Failure(Path.Combine(Own, "Credits.rtf")));
        Assert.Equal("The credits cannot be shown, because cut.rtf could not be read. The RTF document is damaged: its end is missing.", await Failure(OwnFile("cut.rtf", @"{\rtf1 Thanks")));
        Assert.Equal("The credits cannot be shown, because Credits.txt could not be read. This is not an RTF document.", await Failure(OwnFile("Credits.txt", "Thanks")));
        using (new FileStream(OwnFile("locked.rtf"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.StartsWith("The credits cannot be shown, because locked.rtf could not be read. ", await Failure(Path.Combine(Own, "locked.rtf")));
        Assert.Empty(owner.OwnedWindows);
        owner.Close();
    }

    // ---------------------------------------------------------------- splash screen

    [AvaloniaFact]
    [Trait("Parity", "form:frmSplashScreen")]
    [Trait("Parity", "action:frmSplashScreen.labelProgress.Click")]
    [Trait("Parity", "action:frmSplashScreen.pictureBox1.Click")]
    [Trait("Parity", "method:frmSplashScreen.ctor()")]
    [Trait("Parity", "method:frmSplashScreen.moveMe(System.Drawing.Point)")]
    public async Task Splash_screen_shows_the_progress_until_it_closes()
    {
        var splash = new SplashWindow(600);
        splash.Show();
        Assert.Equal((WindowDecorations.None, false), (splash.WindowDecorations, splash.CanResize));
        Assert.Equal(new PixelSize(318, 216), ((Bitmap)Find<Image>(splash, "Picture").Source!).PixelSize);
        Assert.Equal("Universal Patcher", Text(splash, "NameText"));
        // The middle of the splash screen is the middle of the screen.
        PixelRect screen = splash.Screens.ScreenFromWindow(splash)!.WorkingArea;
        Assert.Equal(screen.Center, new PixelRect(splash.Position, PixelSize.FromSize(splash.ClientSize, splash.RenderScaling)).Center);

        // Loads the definitions on another thread, as when the program starts.
        var window = await ShowAsync();
        var progress = Find<TextBlock>(splash, "ProgressText");
        string text = progress.Text!;
        Assert.StartsWith("Loading configurations...\nfiletypes\nPid descriptions\n", text);
        Assert.EndsWith("\nOBD2 Codes\nDone", text);
        // The end can be seen, and the first line that is seen is a whole one.
        var scroll = Find<ScrollViewer>(splash, "ProgressScroll");
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height, scroll.Extent + " in " + scroll.Viewport);
        Assert.Equal(scroll.Extent.Height - scroll.Viewport.Height, scroll.Offset.Y);
        Assert.Equal(0, scroll.Offset.Y % progress.LineHeight);
        ScreenshotInBothThemes(splash, "splash");

        // A click does nothing, as in the original.
        Click(splash, Find<Image>(splash, "Picture"));
        Click(splash, progress);
        Assert.True(splash.IsVisible);

        // Loading again does not reach it any more once it is closed.
        splash.Close();
        await window.ViewModel.InitializeAsync(() => engine.DataFolder);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(text, progress.Text);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(0)]
    [Trait("Parity", "form:frmSplashScreen")]
    [Trait("Parity", "action:frmSplashScreen.this.Load")]
    [Trait("Parity", "action:frmSplashScreen.timer1.Tick")]
    public async Task Splash_screen_closes_by_itself(int seconds)
    {
        var splash = new SplashWindow(seconds);
        var shown = System.Diagnostics.Stopwatch.StartNew();
        splash.Closed += (_, _) => shown.Stop();
        splash.Show();
        await Until(() => !splash.IsVisible, "the splash screen closes");
        Assert.True(shown.Elapsed.TotalSeconds > seconds * 0.9, shown.Elapsed.ToString());
    }

    // ---------------------------------------------------------------- question for a text

    [AvaloniaTheory]
    [InlineData("OkButton", null, "new name")]
    [InlineData(null, PhysicalKey.Enter, "new name")]
    [InlineData("CancelButton", null, null)]
    [InlineData(null, PhysicalKey.Escape, null)]
    [InlineData(null, null, null)]
    [Trait("Parity", "form:FrmAsk")]
    [Trait("Parity", "action:FrmAsk.btnOK.Click>button1_Click")]
    [Trait("Parity", "action:FrmAsk.btnCancel.Click>button2_Click")]
    [Trait("Parity", "control:FrmAsk.TextBox1")]
    [Trait("Parity", "method:FrmAsk.ctor()")]
    public async Task Question_for_a_text(string? button, PhysicalKey? key, string? expected)
    {
        var (dialog, answer) = await Ask(() => AskTextDialog.AskAsync(owner, "Session name?", "Session name:", "2026-12-22-P01"));
        Assert.Equal(("Session name?", "Session name:"), (dialog.Title, Text(dialog, "QuestionText")));
        var box = Find<TextBox>(dialog, "AnswerBox");
        Assert.Equal("2026-12-22-P01", box.Text);
        if (button == "OkButton")
            ScreenshotInBothThemes(dialog, "ask-text");
        // The text is selected, so typing replaces it.
        dialog.KeyTextInput("new name");
        Assert.Equal("new name", box.Text);
        if (button != null)
            Click(dialog, Find<Button>(dialog, button));
        else if (key != null)
            Press(dialog, key.Value);
        else
            dialog.Close();
        Assert.Equal(expected, await Result(answer));
        owner.Close();
    }

    [AvaloniaFact]
    public async Task Empty_answer_is_not_the_same_as_cancelling()
    {
        var (dialog, answer) = await Ask(() => AskTextDialog.AskAsync(owner, "Raw value", "Raw value (HEX):"));
        Click(dialog, Find<Button>(dialog, "OkButton"));
        Assert.Equal("", await Result(answer));
        owner.Close();
    }

    // ---------------------------------------------------------------- definition files

    private DefinitionChoiceRequest TwoLists() => new()
    {
        Title = "Select config files", Prompt = "Select definition files to load for my.bin", CanSkipDuplicates = true,
        TunerFiles = [Path.Combine(TunerPaths.Root, "P01", "12593358.upx"), Path.Combine(TunerPaths.Root, "12593358-new.xml")],
        SelectedTunerFiles = [Path.Combine(TunerPaths.Root, "P01", "12593358.UPX")],
        TableSeekFiles = [Path.Combine(XmlPaths.Root, "TableSeek-p01.xml"), Path.Combine(XmlPaths.Root, "TableSeek-p01_v2.xml"), Path.Combine(XmlPaths.Root, "TableSeek-p01-v3.xml")],
        SelectedTableSeekFiles = [Path.Combine(XmlPaths.Root, "TableSeek-p01.xml")]
    };

    /// <summary>The controls of the lines, from top to bottom.</summary>
    private static List<Control> LinesOf(Window dialog, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var list = Find<ListBox>(dialog, name);
        return Enumerable.Range(0, list.ItemCount).Select(i => list.ContainerFromIndex(i)!).ToList();
    }
    private static List<CheckBox> Boxes(Window dialog, string list) => LinesOf(dialog, list).Select(l => l.GetVisualDescendants().OfType<CheckBox>().Single()).ToList();
    /// <summary>The lines of a list, with "+" in front of the ticked ones.</summary>
    // Exactly a TextBlock: the one for shortcut keys has the whole text too, but does not show its "_".
    private static string[] Lines(Window dialog, string list) => Boxes(dialog, list)
        .Select(b => (b.IsChecked == true ? "+" : "-") + Assert.IsType<TextBlock>(b.GetVisualDescendants().OfType<TextBlock>().Single()).Text).ToArray();

    [AvaloniaFact]
    [Trait("Parity", "form:ConfigSelectDialog.Show()/dialog")]
    [Trait("Parity", "action:ConfigSelectDialog.MakeHeader().all.Click>lambda")]
    [Trait("Parity", "action:ConfigSelectDialog.MakeHeader().none.Click>lambda")]
    [Trait("Parity", "action:ConfigSelectDialog.MakeList().clb.MouseMove>lambda")]
    public async Task Definition_files_are_ticked_in_two_lists()
    {
        var request = TwoLists();
        var (dialog, answer) = await Ask(() => DefinitionsDialog.AskAsync(owner, request));
        Assert.Equal((request.Title, request.Prompt), (dialog.Title, Text(dialog, "PromptText")));
        Assert.Equal(["+12593358.upx", "-12593358-new.xml"], Lines(dialog, "TunerList"));
        Assert.Equal(["+TableSeek-p01.xml", "-TableSeek-p01_v2.xml", "-TableSeek-p01-v3.xml"], Lines(dialog, "SeekList"));
        Assert.True(Find<CheckBox>(dialog, "SkipBox").IsChecked);
        ScreenshotInBothThemes(dialog, "definitions");

        // With the keyboard: the first line of the first list has it, and the tab key leads to the buttons and the next list.
        Press(dialog, PhysicalKey.Space);
        Press(dialog, PhysicalKey.ArrowDown);
        Press(dialog, PhysicalKey.Space);
        Assert.Equal(["-12593358.upx", "+12593358-new.xml"], Lines(dialog, "TunerList"));
        foreach (string next in new[] { "SeekAdd", "SeekAll", "SeekNone" })
        {
            Press(dialog, PhysicalKey.Tab);
            Assert.True(Find<Button>(dialog, next).IsFocused, next);
        }
        Press(dialog, PhysicalKey.Tab);
        Press(dialog, PhysicalKey.Space);
        Assert.Equal(["-TableSeek-p01.xml", "-TableSeek-p01_v2.xml", "-TableSeek-p01-v3.xml"], Lines(dialog, "SeekList"));

        // The buttons of a list only change that list.
        Click(dialog, Find<Button>(dialog, "TunerAll"));
        Click(dialog, Find<Button>(dialog, "SeekNone"));
        Assert.Equal(["+12593358.upx", "+12593358-new.xml"], Lines(dialog, "TunerList"));
        Assert.Equal(["-TableSeek-p01.xml", "-TableSeek-p01_v2.xml", "-TableSeek-p01-v3.xml"], Lines(dialog, "SeekList"));
        Click(dialog, Find<Button>(dialog, "TunerNone"));
        Click(dialog, Find<Button>(dialog, "SeekAll"));

        // A click ticks or unticks a line, also right of its text, and each click of a double click counts.
        var line = Boxes(dialog, "SeekList")[1];
        Point right = line.TranslatePoint(new Point(line.Bounds.Width - 5, line.Bounds.Height / 2), dialog)!.Value;
        dialog.MouseDown(right, MouseButton.Left);
        dialog.MouseUp(right, MouseButton.Left);
        Assert.Equal(["+TableSeek-p01.xml", "-TableSeek-p01_v2.xml", "+TableSeek-p01-v3.xml"], Lines(dialog, "SeekList"));
        Click(dialog, line, 2);
        Assert.Equal(["+TableSeek-p01.xml", "-TableSeek-p01_v2.xml", "+TableSeek-p01-v3.xml"], Lines(dialog, "SeekList"));
        // The keyboard goes on from there.
        Assert.Equal(1, Find<ListBox>(dialog, "SeekList").SelectedIndex);
        Press(dialog, PhysicalKey.ArrowDown);
        Press(dialog, PhysicalKey.Space);
        Assert.Equal(["+TableSeek-p01.xml", "-TableSeek-p01_v2.xml", "-TableSeek-p01-v3.xml"], Lines(dialog, "SeekList"));
        Press(dialog, PhysicalKey.ArrowUp);
        Press(dialog, PhysicalKey.Space);

        dialog.MouseMove(new Point(5, 5));
        dialog.MouseMove(right);
        await Until(() => ToolTip.GetIsOpen(line), "the full path of the line under the mouse appears");
        Assert.Equal(request.TableSeekFiles[1], ToolTip.GetTip(line));

        Click(dialog, Find<CheckBox>(dialog, "SkipBox"));
        Click(dialog, Find<Button>(dialog, "OkButton"));
        var choice = await Result(answer);
        Assert.NotNull(choice);
        Assert.Empty(choice.TunerFiles);
        Assert.Equal(request.TableSeekFiles.Take(2), choice.TableSeekFiles);
        Assert.False(choice.SkipDuplicates);
        owner.Close();
    }

    [AvaloniaTheory]
    [InlineData("CancelButton", null)]
    [InlineData(null, PhysicalKey.Escape)]
    [InlineData(null, null)]
    [Trait("Parity", "form:ConfigSelectDialog.Show()/dialog")]
    public async Task Cancelling_the_definition_files_gives_no_answer(string? button, PhysicalKey? key)
    {
        var (dialog, answer) = await Ask(() => DefinitionsDialog.AskAsync(owner, TwoLists()));
        Click(dialog, Find<Button>(dialog, "SeekAll"));
        if (button != null)
            Click(dialog, Find<Button>(dialog, button));
        else if (key != null)
            Press(dialog, key.Value);
        else
            dialog.Close();
        Assert.Null(await Result(answer));
        owner.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "form:ConfigSelectDialog.Show()/dialog")]
    [Trait("Parity", "action:ConfigSelectDialog.MakeHeader().add.Click>lambda")]
    [Trait("Parity", "engine:UniversalPatcher.ConfigSelectDialog.Item")]
    public async Task Own_definition_files_can_be_added_to_empty_lists()
    {
        // Both lists are there although nothing was found: that is what holding Shift while opening a file is for.
        var (shown, answer) = await Ask(() => DefinitionsDialog.AskAsync(owner, new DefinitionChoiceRequest
        {
            Title = "Select config files", Prompt = "Select definition files to load for my.bin", CanSkipDuplicates = true,
            TunerFiles = [], SelectedTunerFiles = [], TableSeekFiles = [Path.Combine(XmlPaths.Root, "TableSeek-p01.xml")], SelectedTableSeekFiles = []
        }));
        var dialog = (DefinitionsDialog)shown;
        Assert.Equal(["-TableSeek-p01.xml"], Lines(dialog, "SeekList"));
        Assert.Empty(Lines(dialog, "TunerList"));

        string mine = OwnFile("mine.upx"), other = OwnFile("other.xml");
        dialog.Storage = FakeStorage.With(_ => [mine, other], out var picker);
        Click(dialog, Find<Button>(dialog, "TunerAdd"));
        await Until(() => Lines(dialog, "TunerList").Length == 2, "the files are added");
        Assert.Equal([$"+mine.upx   [{Own}]", $"+other.xml   [{Own}]"], Lines(dialog, "TunerList"));
        var asked = (FilePickerOpenOptions)picker.Asked!;
        Assert.Equal(("Select Tuner config files", true, TunerPaths.Root), (asked.Title, asked.AllowMultiple, asked.SuggestedStartLocation!.Path.LocalPath));
        Assert.Equal(["Definition files (*.upx;*.xml)", "All files (*.*)"], asked.FileTypeFilter!.Select(t => t.Name));
        Assert.Equal(["*.upx", "*.xml"], asked.FileTypeFilter![0].Patterns!.Take(2).Order());
        ScreenshotInBothThemes(dialog, "definitions-added");

        // Cancelling the file window changes nothing. One that cannot open says why.
        dialog.Storage = FakeStorage.With(_ => [], out picker);
        Click(dialog, Find<Button>(dialog, "SeekAdd"));
        await Until(() => picker.Asked != null, "the file window is asked for");
        Assert.False(Find<TextBlock>(dialog, "ProblemText").IsVisible);
        dialog.Storage = FakeStorage.With(_ => throw new InvalidOperationException("no file chooser"));
        Click(dialog, Find<Button>(dialog, "TunerAdd"));
        await Until(() => Find<TextBlock>(dialog, "ProblemText").IsVisible, "the problem is shown");
        Assert.Equal("The file window could not be opened: no file chooser", Text(dialog, "ProblemText"));
        Assert.Equal((2, "-TableSeek-p01.xml"), (Lines(dialog, "TunerList").Length, Assert.Single(Lines(dialog, "SeekList"))));

        // A file that is there already is ticked, not added again.
        dialog.Storage = FakeStorage.With(_ => [Path.Combine(XmlPaths.Root, "TableSeek-p01.xml")], out picker);
        Click(dialog, Find<Button>(dialog, "SeekAdd"));
        await Until(() => Lines(dialog, "SeekList") is ["+TableSeek-p01.xml"], "the file is ticked", () => string.Join(", ", Lines(dialog, "SeekList")));
        asked = (FilePickerOpenOptions)picker.Asked!;
        Assert.Equal(("Select TableSeek files", XmlPaths.Root), (asked.Title, asked.SuggestedStartLocation!.Path.LocalPath));
        Assert.False(Find<TextBlock>(dialog, "ProblemText").IsVisible);

        // The keyboard goes on from the added line, where Enter means OK.
        Press(dialog, PhysicalKey.Enter);
        var choice = await Result(answer);
        Assert.Equal([mine, other], choice!.TunerFiles);
        Assert.Equal([Path.Combine(XmlPaths.Root, "TableSeek-p01.xml")], choice.TableSeekFiles);
        Assert.True(choice.SkipDuplicates);
        owner.Close();
    }

    /// <summary>The engine finds five TableSeek files for an E39 and asks on its worker thread, as with a real file.</summary>
    [AvaloniaFact]
    [Trait("Parity", "form:FileSelectDialog.Show()/dialog")]
    [Trait("Parity", "action:FileSelectDialog.Show().add.Click>lambda")]
    [Trait("Parity", "action:FileSelectDialog.Show().bottom.Resize>lambda")]
    [Trait("Parity", "engine:UniversalPatcher.FileSelectDialog")]
    public async Task Engine_asks_which_TableSeek_files_to_use()
    {
        using var bin = engine.OpenSynthetic("e39-good");
        HostServices.ChooseDefinitions = request => Dispatcher.UIThread.InvokeAsync(() => DefinitionsDialog.AskAsync(owner, request)).GetAwaiter().GetResult();
        var (shown, answer) = await Ask(() => Task.Run(bin.Pcm.GetTableSeekFiles));
        var dialog = (DefinitionsDialog)shown;
        Assert.Equal("Select TableSeek files", dialog.Title);
        Assert.Equal("Multiple TableSeek files found for " + Path.GetFileName(bin.Path) + ". Select files to use:", Text(dialog, "PromptText"));
        Assert.Equal(["+TableSeek-e38.xml", "-TableSeek-e39.xml", "-TableSeek-e39_nbb.xml", "-TableSeek-e39a.xml", "-TableSeek-e39a_nbb.xml"], Lines(dialog, "SeekList").OrderBy(l => l[1..], StringComparer.Ordinal));
        // This question has one list, and duplicates are no part of it.
        Assert.DoesNotContain(dialog.GetVisualDescendants().OfType<Control>(), c => c.Name is "TunerList" or "TunerAdd" or "SkipBox");
        ScreenshotInBothThemes(dialog, "tableseek-files");

        // The buttons stay at the edge, whatever the size.
        foreach (double width in new[] { dialog.MinWidth, 900 })
        {
            (dialog.Width, dialog.Height) = (width, dialog.MinHeight);
            Dispatcher.UIThread.RunJobs();
            var ok = Find<Button>(dialog, "OkButton");
            Assert.Equal(new Point(width - 20, dialog.MinHeight - 20), ok.TranslatePoint(new Point(ok.Bounds.Width, ok.Bounds.Height), dialog)!.Value);
            Assert.True(Find<ListBox>(dialog, "SeekList").Bounds.Height > 60);
        }
        dialog.Height = 500;

        string mine = OwnFile("TableSeek-mine.xml");
        dialog.Storage = FakeStorage.With(_ => [mine], out var picker);
        Click(dialog, Find<Button>(dialog, "SeekAdd"));
        await Until(() => Lines(dialog, "SeekList").Contains($"+TableSeek-mine.xml   [{Own}]"), "the file is added");
        Assert.Equal(("Select TableSeek files", XmlPaths.Root), (((FilePickerOpenOptions)picker.Asked!).Title, ((FilePickerOpenOptions)picker.Asked!).SuggestedStartLocation!.Path.LocalPath));
        Click(dialog, Find<Button>(dialog, "OkButton"));
        List<string> used = await Result(answer);
        Assert.Equal(["TableSeek-e38.xml", "TableSeek-mine.xml"], used.Select(Path.GetFileName));

        // Asked only once per file.
        Assert.Same(used, await Task.Run(bin.Pcm.GetTableSeekFiles));
        Assert.Empty(owner.OwnedWindows);
        owner.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Parity", "form:ConfigSelectDialog.Show()/dialog")]
    [Trait("Parity", "engine:UniversalPatcher.ConfigSelectDialog")]
    public async Task Engine_asks_for_definitions_when_Shift_is_held(bool ok)
    {
        using var bin = engine.OpenSynthetic("e38-good");   // One TableSeek file, so without Shift there is nothing to ask.
        HostServices.ModifierKeys = () => Keys.Shift;
        HostServices.ChooseDefinitions = request => Dispatcher.UIThread.InvokeAsync(() => DefinitionsDialog.AskAsync(owner, request)).GetAwaiter().GetResult();
        var (shown, answer) = await Ask(() => Task.Run(() =>
        {
            bin.Pcm.AutoLoadTunerConfig(false);
            return bin.Pcm.TableSeekFiles.ToArray();
        }));
        Assert.Equal(("Select config files", "Select definition files to load for " + Path.GetFileName(bin.Path)), (shown.Title, Text(shown, "PromptText")));
        Assert.Empty(Lines(shown, "TunerList"));
        Assert.Equal(["+TableSeek-e38.xml"], Lines(shown, "SeekList"));
        Assert.True(Find<CheckBox>(shown, "SkipBox").IsChecked);
        Click(shown, Find<Button>(shown, ok ? "OkButton" : "CancelButton"));
        Assert.Equal(ok ? ["TableSeek-e38.xml"] : [], (await Result(answer)).Select(Path.GetFileName));

        HostServices.ModifierKeys = () => Keys.None;
        await Task.Run(() => bin.Pcm.AutoLoadTunerConfig(false));
        Assert.Empty(owner.OwnedWindows);
        owner.Close();
    }

    // ---------------------------------------------------------------- one file

    private static readonly string[] SeekFiles = ["TableSeek-p12.xml", "TableSeek-p12b.xml", "TableSeek-p12c.xml"];
    private static string[] InXml(params string[] names) => names.Select(n => Path.Combine(XmlPaths.Root, n)).ToArray();

    private async Task<(ChooseFileDialog Dialog, Task<string?> Answer)> AskFile(string? selected, params string[] files)
    {
        var (dialog, answer) = await Ask(() => ChooseFileDialog.AskAsync(owner, "Edit TableSeek", "Several TableSeek files found for this platform. Select the file to edit:", files, selected));
        return ((ChooseFileDialog)dialog, answer);
    }
    private static string[] FileLines(Window dialog) => LinesOf(dialog, "FileList").Cast<ListBoxItem>()
        .Select(i => (i.IsSelected ? "*" : "") + i.GetVisualDescendants().OfType<TextBlock>().Single().Text).ToArray();

    [AvaloniaTheory]
    [InlineData("OkButton")]
    [InlineData("DoubleClick")]
    [InlineData("Enter")]
    [InlineData("CancelButton")]
    [InlineData("Escape")]
    [InlineData("Close")]
    [Trait("Parity", "form:FileSelectDialog.ShowSingle()/dialog")]
    [Trait("Parity", "action:FileSelectDialog.ShowSingle().lb.DoubleClick>lambda")]
    [Trait("Parity", "action:FileSelectDialog.ShowSingle().bottom.Resize>lambda")]
    [Trait("Parity", "engine:UniversalPatcher.FileSelectDialog")]
    public async Task One_file_is_chosen_from_a_list(string how)
    {
        // Asked the way engine code does it. A file that is listed twice appears once.
        string[] files = InXml(SeekFiles);
        HostServices.ChooseFile = request => Dispatcher.UIThread.InvokeAsync(() => ChooseFileDialog.AskAsync(owner, request.Title, request.Prompt, request.Files, request.SelectedFile)).GetAwaiter().GetResult();
        var (dialog, answer) = await Ask(() => Task.Run(() => FileSelectDialog.ShowSingle("Edit TableSeek", "Select the file to edit:", [.. files, files[0].ToUpperInvariant()], files[1].ToLowerInvariant())));
        Assert.Equal(("Edit TableSeek", "Select the file to edit:"), (dialog.Title, Text(dialog, "QuestionText")));
        Assert.Equal([$"TableSeek-p12.xml   ({XmlPaths.Root})", $"*TableSeek-p12b.xml   ({XmlPaths.Root})", $"TableSeek-p12c.xml   ({XmlPaths.Root})"], FileLines(dialog));
        if (how == "OkButton")
        {
            ScreenshotInBothThemes(dialog, "choose-file");
            (dialog.Width, dialog.Height) = (dialog.MinWidth, dialog.MinHeight);
            Dispatcher.UIThread.RunJobs();
            var ok = Find<Button>(dialog, "OkButton");
            Assert.Equal(new Point(dialog.MinWidth - 20, dialog.MinHeight - 20), ok.TranslatePoint(new Point(ok.Bounds.Width, ok.Bounds.Height), dialog)!.Value);
            Screenshot(dialog, "choose-file-small");
        }

        if (how == "DoubleClick")
        {
            // Below the last line there is nothing to choose.
            var list = Find<ListBox>(dialog, "FileList");
            Point empty = list.TranslatePoint(new Point(20, list.Bounds.Height - 5), dialog)!.Value;
            for (int i = 0; i < 2; i++)
            {
                dialog.MouseDown(empty, MouseButton.Left);
                dialog.MouseUp(empty, MouseButton.Left);
            }
            Assert.True(dialog.IsVisible);
            Click(dialog, LinesOf(dialog, "FileList")[2], 2);
        }
        else
        {
            Press(dialog, PhysicalKey.ArrowDown);
            Assert.StartsWith("*TableSeek-p12c.xml", FileLines(dialog)[2]);
            if (how == "Close")
                dialog.Close();
            else if (Enum.TryParse(how, out PhysicalKey key))
                Press(dialog, key);
            else
                Click(dialog, Find<Button>(dialog, how));
        }
        Assert.Equal(how is "OkButton" or "DoubleClick" or "Enter" ? files[2] : null, await Result(answer));
        owner.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "form:FileSelectDialog.ShowSingle()/dialog")]
    [Trait("Parity", "action:FileSelectDialog.ShowSingle().browse.Click>lambda")]
    public async Task Another_file_can_be_browsed_for()
    {
        // An unknown file to start with means the first one.
        var (dialog, answer) = await AskFile("no such file.xml", InXml(SeekFiles));
        Assert.StartsWith("*TableSeek-p12.xml", FileLines(dialog)[0]);
        string mine = OwnFile("mine.xml");
        dialog.Storage = FakeStorage.With(_ => [mine], out var picker);
        Click(dialog, Find<Button>(dialog, "BrowseButton"));
        await Until(() => FileLines(dialog).Length == 4, "the file is added");
        Assert.Equal($"*mine.xml   ({Own})", FileLines(dialog)[3]);
        var asked = (FilePickerOpenOptions)picker.Asked!;
        Assert.Equal((false, XmlPaths.Root), (asked.AllowMultiple, asked.SuggestedStartLocation!.Path.LocalPath));
        Assert.Equal(["XML files (*.xml)", "All files (*.*)"], asked.FileTypeFilter!.Select(t => t.Name));

        // The next time it starts in the folder of the selected file. A file that is there already is only selected.
        dialog.Storage = FakeStorage.With(_ => [InXml(SeekFiles)[1]], out picker);
        Click(dialog, Find<Button>(dialog, "BrowseButton"));
        await Until(() => FileLines(dialog)[1].StartsWith('*'), "the file is selected");
        Assert.Equal(Own, ((FilePickerOpenOptions)picker.Asked!).SuggestedStartLocation!.Path.LocalPath);
        Assert.Equal(4, FileLines(dialog).Length);

        dialog.Storage = FakeStorage.With(_ => throw new InvalidOperationException("no file chooser"));
        Click(dialog, Find<Button>(dialog, "BrowseButton"));
        await Until(() => Find<TextBlock>(dialog, "ProblemText").IsVisible, "the problem is shown");
        Assert.Equal("The file window could not be opened: no file chooser", Text(dialog, "ProblemText"));
        ScreenshotInBothThemes(dialog, "choose-file-problem");
        Click(dialog, Find<Button>(dialog, "OkButton"));
        Assert.Equal(InXml(SeekFiles)[1], await Result(answer));
        owner.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "form:FileSelectDialog.ShowSingle()/dialog")]
    public async Task Without_files_only_browsing_leads_to_an_answer()
    {
        var (dialog, answer) = await AskFile(null);
        Assert.False(Find<Button>(dialog, "OkButton").IsEffectivelyEnabled);
        dialog.Storage = FakeStorage.With(_ => [OwnFile("mine.xml")]);
        Click(dialog, Find<Button>(dialog, "BrowseButton"));
        await Until(() => FileLines(dialog).Length == 1, "the file is added");
        Click(dialog, Find<Button>(dialog, "OkButton"));
        Assert.Equal(Path.Combine(Own, "mine.xml"), await Result(answer));
        owner.Close();
    }
}
