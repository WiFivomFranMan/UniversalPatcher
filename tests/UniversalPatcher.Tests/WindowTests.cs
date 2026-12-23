using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;
using Button = Avalonia.Controls.Button;

namespace UniversalPatcher.Tests;

/// <summary>Opening files, and what the window shows about them.</summary>
[Collection(EngineCollection.Name)]
public sealed class WindowTests(EngineFixture engine) : WindowTest(engine)
{
    private readonly EngineFixture engine = engine;

    [AvaloniaFact]
    public async Task Empty_window_offers_to_open_a_file()
    {
        var window = await ShowAsync();
        Assert.True(Find<Button>(window, "OpenButton").IsEffectivelyEnabled);
        Assert.Equal("No file open", Text(window, "FileNameText"));
        Screenshot(window, "start");
        window.Close();
    }

    // ---------------------------------------------------------------- opening files

    [AvaloniaTheory]
    [InlineData("button", "e38-good")]
    [InlineData("shortcut", "cal-p01")]
    [InlineData("menu", "tun-one")]
    [InlineData("menu", "phz-one")]
    [InlineData("button", "ols-old-second")]
    [Trait("Parity", "action:FrmPatcher.openToolStripMenuItem.Click")]
    [Trait("Parity", "format:ext/bin")]
    [Trait("Parity", "format:ext/cal")]
    [Trait("Parity", "format:ext/ols")]
    [Trait("Parity", "format:ext/phz")]
    [Trait("Parity", "format:ext/tun")]
    public async Task Open_button_menu_and_shortcut_open_the_picked_file(string how, string name)
    {
        using var bin = engine.OpenSynthetic(name);
        var window = await ShowAsync();
        window.Storage = FakeStorage.With(_ => [bin.Path], out var picker);
        if (how == "button")
            Click(window, Find<Button>(window, "OpenButton"));
        else if (how == "menu")
            ClickMenu(window, "FileMenu", "OpenItem");
        else
            Shortcut(window, PhysicalKey.O);
        await Until(() => window.ViewModel is { HasFile: true, IsBusy: false }, "the picked file opens");
        var types = ((FilePickerOpenOptions)picker.Asked!).FileTypeFilter!;
        string[] shown = ["*.bin", "*.phz", "*.cal", "*.tun", "*.ols"];
        Assert.Equal(OperatingSystem.IsLinux() ? shown.Concat(shown.Select(s => s.ToUpperInvariant())) : shown, types[0].Patterns);
        Assert.Equal(["*"], types[^1].Patterns);
        string file = Path.GetFileName(bin.Path);
        Assert.Equal(file, Text(window, "FileNameText"));
        Assert.Equal(file + " - Universal Patcher", window.Title);
        var original = SegmentTests.Recorded(name);
        Assert.Contains("OS " + original.GetProperty("os").GetString(), Text(window, "SummaryText"));
        Assert.Equal(original.GetProperty("segments").EnumerateArray().Where(s => !s.GetProperty("missing").GetBoolean()).Select(s => s.GetProperty("name").GetString()),
            ((IEnumerable<SegmentRow>)Find<DataGrid>(window, "SegmentGrid").ItemsSource).Select(r => r.Name));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Cancelling_the_picker_changes_nothing()
    {
        using var bin = engine.OpenSynthetic("e38-good");
        var window = await ShowAsync(bin.Path);
        bool asked = false;
        window.Storage = FakeStorage.With(_ =>
        {
            asked = true;
            return [];
        });
        Click(window, Find<Button>(window, "OpenButton"));
        await Until(() => asked && !window.ViewModel.IsBusy, "the file window is closed");
        Assert.Equal("e38-good.bin", Text(window, "FileNameText"));
        Assert.Equal("8 segments", Text(window, "StatusText"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Picker_problems_are_reported()
    {
        var window = await ShowAsync();
        window.Storage = FakeStorage.With(_ => throw new PlatformNotSupportedException("no file chooser"));
        Click(window, Find<Button>(window, "OpenButton"));
        await Until(() => window.ViewModel.Status.Contains("no file chooser"), "the problem is shown");
        Assert.Equal("The file window could not be opened: no file chooser", Text(window, "StatusText"));

        window.Storage = FakeStorage.With(_ => ["content://phone/tune%20one.bin"]);
        Click(window, Find<Button>(window, "OpenButton"));
        await Until(() => window.ViewModel.Status.StartsWith("tune one.bin"), "the problem is shown");
        Assert.StartsWith("tune one.bin is not in a folder", Text(window, "StatusText"));
        Assert.Contains(LogOf(window), l => l.StartsWith("tune one.bin is not in a folder"));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.this.DragEnter")]
    [Trait("Parity", "action:FrmPatcher.this.DragDrop")]
    public async Task Every_dropped_file_opens_and_the_last_one_stays()
    {
        using var bin = engine.OpenSynthetic("e38-good");
        string second = CopyOf(bin.Path, "second.bin");
        var window = await ShowAsync();
        DragDropEffects Drop(params DataTransferItem[] items)
        {
            var data = new DataTransfer();
            foreach (var item in items)
                data.Add(item);
            DragDropEffects effect = DragDropEffects.Copy | DragDropEffects.Move;
            // Avalonia tells the system about the effect in the event itself, so read it after the window's own handler.
            void Read(object? sender, DragEventArgs e) => effect = e.DragEffects;
            window.AddHandler(DragDrop.DragOverEvent, Read);
            foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
                window.DragDrop(new Point(400, 300), step, data, DragDropEffects.Copy | DragDropEffects.Move);
            window.RemoveHandler(DragDrop.DragOverEvent, Read);
            Dispatcher.UIThread.RunJobs();
            return effect;
        }

        Assert.Equal(DragDropEffects.None, Drop(DataTransferItem.CreateText("only text")));
        Assert.Equal("Only files can be dropped here.", Text(window, "StatusText"));

        Assert.Equal(DragDropEffects.Copy, Drop(DataTransferItem.CreateFile(FakeFile.At(bin.Path)), DataTransferItem.CreateFile(FakeFile.At(second))));
        await Until(() => window.ViewModel is { Report.FileName: "second.bin", IsBusy: false }, "both files open");
        string[] log = LogOf(window);
        int first = Array.FindIndex(log, l => l == "e38-good.bin (e38 (v 3))"), last = Array.FindIndex(log, l => l == "second.bin (e38 (v 3))");
        Assert.True(first >= 0 && last > first, string.Join("\n", log));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_file_dropped_while_another_opens_is_opened_next()
    {
        using var first = engine.OpenSynthetic("e38-good");
        using var second = new OpenedBin(CopyOf(first.Path, "second.bin"));
        var window = await ShowAsync();
        await Task.WhenAll(window.ViewModel.OpenAsync(first.Path), window.ViewModel.OpenAsync(second.Path));
        Assert.Equal("second.bin", window.ViewModel.Report!.FileName);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("e38-good.bin", "8 segments")]
    [InlineData("mistyped.bin", "Could not open mistyped.bin. The log has the reason.")]
    public async Task A_file_on_the_command_line_opens_or_says_why_not(string name, string status)
    {
        using var bin = engine.OpenSynthetic("e38-good");
        var window = new MainWindow();
        window.Show();
        window.Start(() => engine.DataFolder, [Path.Combine(Path.GetDirectoryName(bin.Path)!, name)]);
        await Until(() => window.ViewModel.Status == status, status);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Unknown_file_says_so_instead_of_showing_an_empty_list()
    {
        string file = Path.Combine(engine.DataFolder, "random.bin");
        byte[] data = new byte[0x80000];
        new Random(1).NextBytes(data);
        File.WriteAllBytes(file, data);

        var window = await ShowAsync(file);
        Assert.True(Find<TextBlock>(window, "NotRecognisedText").IsEffectivelyVisible);
        Assert.False(Find<DataGrid>(window, "SegmentGrid").IsEffectivelyVisible);
        Assert.Equal("random.bin", Text(window, "FileNameText"));
        // Nothing to fix or to tell about it, but it can be saved under another name.
        Assert.False(Find<Button>(window, "FixButton").IsEffectivelyEnabled);
        Assert.False(MenuItemOf(window, "FixItem").IsEnabled);
        Assert.False(MenuItemOf(window, "LogInfoItem").IsEnabled);
        Assert.True(Find<Button>(window, "SaveButton").IsEffectivelyEnabled);
        Screenshot(window, "unknown-file");
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("e83a-truncated")]
    [InlineData("e83b-truncated")]
    [InlineData("p01-p59-stock")]   // "No valid version" is logged whenever that value is read.
    public async Task Log_of_an_opened_file_has_each_line_as_often_as_the_original(string name)
    {
        using var bin = engine.OpenSynthetic(name);
        var original = SegmentTests.Recorded(name);
        // The recording goes on with what fixing the checksums logs. Here that only happens when the user asks for it.
        var want = SegmentTests.Lines(original.GetProperty("log")).TakeWhile(l => l != "Fixing Checksums:")
            .Concat(SegmentTests.Lines(original.GetProperty("info").GetProperty("all"))).Where(l => l.Trim() != "")
            .Select(l => l.Replace("frmPatcher, line #: ", "")).ToList();
        var window = await ShowAsync();
        int start = Find<LogView>(window, "LogText").Document.TextLength;
        await window.ViewModel.OpenAsync(bin.Path);
        Dispatcher.UIThread.RunJobs();
        var got = SegmentTests.NormaliseLog(Find<LogView>(window, "LogText").Document.Text[start..], engine.DataFolder).Where(l => l.Trim() != "").ToList();
        // The platform's config is created the first time and read after that.
        Assert.Empty(want.Concat(got).Distinct().Where(l => !l.Contains(" Platform config: ")).Where(l => want.Count(w => w == l) != got.Count(g => g == l))
            .Select(l => $"original {want.Count(w => w == l)} times, new {got.Count(g => g == l)} times: {l}"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_open_gives_the_reason_and_leaves_nothing_of_the_previous_file()
    {
        using var bin = engine.OpenSynthetic("p01-p59-good");
        var window = await ShowAsync(bin.Path);
        Assert.True(Find<TextBlock>(window, "ChecksumText").IsEffectivelyVisible);
        await window.ViewModel.OpenAsync(Path.Combine(engine.DataFolder, "nope.bin"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Could not open nope.bin. The log has the reason.", Text(window, "StatusText"));
        Assert.Contains(LogOf(window), l => l.Contains("Could not find file") && l.Contains("nope.bin"));
        Assert.Equal("No file open", Text(window, "FileNameText"));
        Assert.Equal("Universal Patcher", window.Title);
        Assert.False(Find<TextBlock>(window, "ChecksumText").IsEffectivelyVisible);
        Assert.False(Find<DataGrid>(window, "SegmentGrid").IsEffectivelyVisible);
        Assert.True(window.ViewModel.CanOpen);
        Screenshot(window, "failed-open");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Two_matching_platforms_are_named_in_the_log()
    {
        using var bin = engine.OpenSynthetic("e40-multimatch");
        var window = await ShowAsync(bin.Path);
        Assert.Contains("could not be listed", Text(window, "NotRecognisedText"));
        Assert.Contains(LogOf(window), l => l.Contains("More than one platform matches") && l.Contains("e40.xml") && l.Contains("p01-p59.xml"));
        window.Close();
    }

    // ---------------------------------------------------------------- what the list shows

    /// <summary>Every cell on screen against what the original program reported for the same file.</summary>
    [AvaloniaTheory]
    [InlineData("p01-p59-good")]
    [InlineData("p01-p59-badsum")]
    [InlineData("p01-p59-stock")]
    [InlineData("e38-badsum")]
    [InlineData("e38-noeeprom")]
    [InlineData("e39-noseek")]
    [InlineData("e55-badsum")]
    [InlineData("e83a-truncated")]
    [InlineData("e83b-truncated")]
    [InlineData("ngc3-good")]
    public async Task Every_cell_shows_what_the_original_reported(string name)
    {
        using var bin = engine.OpenSynthetic(name);
        using var recorded = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repo.Root, "tests", "golden", name + ".json")));
        var original = recorded.RootElement;
        var window = await ShowAsync(bin.Path);
        var grid = Find<DataGrid>(window, "SegmentGrid");
        var rows = ((IEnumerable<SegmentRow>)grid.ItemsSource).ToList();
        var segments = original.GetProperty("segments").EnumerateArray().ToList();
        Assert.Equal(segments.Count, rows.Count);

        int compared = 0, failed = 0, unreadable = 0;
        var differences = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            // A leading "!" is the error the original's own code ran into.
            string Value(string field) => segments[i].GetProperty(field).GetString()!.Trim() is var s && s.StartsWith('!') ? "" : s;
            void Expect(string header, string want)
            {
                var cell = Cell(grid, rows[i], header);
                if ((cell.Text ?? "") != want)
                    differences.Add($"{Value("name")}, {header}: \"{cell.Text}\" instead of \"{want}\"");
                if (cell.TextLayout.WidthIncludingTrailingWhitespace > cell.Bounds.Width + 0.5)
                    differences.Add($"{Value("name")}, {header}: \"{cell.Text}\" is cut off");
            }
            bool hidden = segments[i].GetProperty("hidden").GetBoolean();
            Expect("Segment", Value("name"));
            Expect("Part number", hidden ? "" : Value("pn"));
            Expect("Version", hidden ? "" : Value("ver"));
            Expect("Nr", hidden ? "" : Value("segNr"));
            Expect("Size (hex)", hidden ? "" : Value("size"));
            Expect("Address", hidden ? "" : Value("address"));
            Expect("CVN", Value("cvn"));
            Expect("Stock", Value("stock") == "[n/a]" ? "" : Value("stock").Trim('[', ']'));

            var states = new List<string>();
            foreach (string cs in new[] { "cs1", "cs2" })
            {
                var config = bin.Pcm.Segments[i];
                bool defined = (cs == "cs1" ? config.Checksum1Method : config.Checksum2Method) != Upatcher.CSMethod.None;
                var ok = segments[i].GetProperty(cs + "Ok");
                string stored = Value(cs), right = Value(cs + "Calc");
                string state = !defined ? "" : ok.ValueKind == JsonValueKind.String || right == "" ? "unreadable" : ok.ValueKind.ToString();
                states.Add(state);
                string header = cs == "cs1" ? "Checksum 1" : "Checksum 2";
                Expect(header, state switch
                {
                    "" => cs == "cs1" && config.Eeprom ? Value("eepromKey").EndsWith("[OK]") ? "Key OK" : "Key wrong" : "",
                    "unreadable" => $"{(ok.ValueKind == JsonValueKind.Null ? "" : stored)}  (cannot be checked)".Trim(),
                    "True" => "OK  " + stored,
                    "False" => $"{stored}, should be {right}",
                    _ => right + "  (not stored)"
                });
                var cell = Cell(grid, rows[i], header);
                Assert.Equal(state == "True" || cell.Text == "Key OK", cell.Classes.Contains("ok"));
                Assert.Equal(state is "False" or "unreadable" || cell.Text == "Key wrong", cell.Classes.Contains("fail"));
            }
            compared += states.Contains("True") || states.Contains("False") ? 1 : 0;
            failed += states.Contains("False") ? 1 : 0;
            unreadable += states.Contains("unreadable") ? 1 : 0;

            string details = Cell(grid, rows[i], "Details").Text ?? "";
            if (segments[i].TryGetProperty("eepromKey", out var eepromKey) && !details.Contains(eepromKey.GetString()!.Trim()))
                differences.Add($"{Value("name")}, Details: the key is missing");
            if (!hidden)
                foreach (string line in Value("extraInfo").Split('\n').Where(l => l.Trim() != ""))
                    if (!details.Contains(line.Trim()))
                        differences.Add($"{Value("name")}, Details: \"{line.Trim()}\" is missing");
            bool damaged = new[] { "pn", "ver", "segNr", "size", "address", "cs1", "cs2", "cs1Calc", "cs2Calc", "cvn", "stock", "extraInfo" }
                .Any(f => segments[i].GetProperty(f).GetString()!.StartsWith('!'));
            if (damaged != details.Contains("Could not be read completely: "))
                differences.Add($"{Value("name")}, Details: damaged {damaged}, but shows \"{details}\"");
        }
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences.Take(20)));

        string summary = Text(window, "SummaryText"), checksums = Text(window, "ChecksumText");
        Assert.Contains("Platform " + original.GetProperty("configFile").GetString() + " (v ", summary);
        Assert.Contains("OS " + original.GetProperty("os").GetString() + " ", summary);
        Assert.Contains($"{original.GetProperty("size").GetInt32():N0} bytes", summary);
        bool keyWrong = segments.Any(s => s.TryGetProperty("eepromKey", out var key) && key.GetString()!.EndsWith("[Fail]"));
        if (failed > 0)
            Assert.StartsWith($"Checksum mismatch in {failed} of {compared} checked segment{(compared == 1 ? "" : "s")}", checksums);
        else if (compared > 0)
            Assert.StartsWith($"Checksums match in {(unreadable > 0 || keyWrong ? "" : "all ")}{compared} checked segment{(compared == 1 ? "" : "s")}", checksums);
        Assert.Equal(unreadable > 0, checksums.Contains($"{unreadable} could not be checked"));
        Assert.Equal(keyWrong, checksums.Contains("EEPROM key is wrong"));
        var classes = Find<TextBlock>(window, "ChecksumText").Classes;
        Assert.Equal(failed == 0 && unreadable == 0 && !keyWrong && compared > 0, classes.Contains("ok"));
        Assert.Equal(failed > 0 || unreadable > 0 || keyWrong, classes.Contains("fail"));

        grid.ScrollIntoView(rows[0], grid.Columns[0]);
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, name);
        if (name == "p01-p59-good")
        {
            window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();
            Screenshot(window, name + "-dark");
        }
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("e38-badsum")]
    [InlineData("p01-p59-badsum")]
    public async Task Addresses_are_visible_without_scrolling(string name)
    {
        using var bin = engine.OpenSynthetic(name);
        var window = await ShowAsync(bin.Path);
        var grid = Find<DataGrid>(window, "SegmentGrid");
        double left = grid.Columns.TakeWhile(c => (string)c.Header != "Details").Sum(c => c.ActualWidth);
        Assert.True(left <= grid.Bounds.Width, $"The addresses end at {left} of {grid.Bounds.Width}");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Log_of_the_opened_file_is_on_screen()
    {
        using var bin = engine.OpenSynthetic("e38-good");
        var window = await ShowAsync(bin.Path);
        foreach (string line in bin.Log.ReplaceLineEndings("\n").Split('\n').Where(l => l != ""))
            Assert.Contains(line, LogOf(window));
        Assert.Contains("Loading file: e38.xml [OK]", LogOf(window));
        // The end is in view, and the text fills the room there is.
        string[] visible = VisibleLog(window);
        Assert.Equal([" EEPROM_DATA ", ""], visible[^2..]);
        Assert.True(visible.Length >= 8, string.Join("\n", visible));
        window.Close();
    }

    private static SegmentReport Segment(string name, ChecksumState first, ChecksumState second = ChecksumState.None, string key = "") => new()
    {
        Name = name, EepromKey = key,
        Checksum1 = new ChecksumReport { State = first, Stored = "1111", Calculated = "2222" },
        Checksum2 = new ChecksumReport { State = second, Stored = "3333", Calculated = "4444" }
    };

    public static TheoryData<string, SegmentReport[], string[], string, string> Headers => new()
    {
        { "all good", [Segment("A", ChecksumState.Ok, ChecksumState.Ok), Segment("B", ChecksumState.Ok)], [], "Checksums match in all 2 checked segments", "ok" },
        { "only checksum 2 is wrong", [Segment("A", ChecksumState.Ok, ChecksumState.Fail), Segment("B", ChecksumState.Ok)], [], "Checksum mismatch in 1 of 2 checked segments", "fail" },
        { "one unreadable", [Segment("A", ChecksumState.Ok), Segment("B", ChecksumState.Unreadable)], [], "Checksums match in 1 checked segment, 1 could not be checked", "fail" },
        { "nothing readable", [Segment("A", ChecksumState.Unreadable)], [], "1 could not be checked", "fail" },
        { "one missing", [Segment("A", ChecksumState.Ok)], ["B"], "Checksums match in 1 checked segment, 1 not found in the file", "" },
        { "wrong key", [Segment("A", ChecksumState.Ok), Segment("E", ChecksumState.None, key: "Seed: 1 [Fail]")], [], "Checksums match in 1 checked segment, the EEPROM key is wrong", "fail" },
        { "nothing to compare", [Segment("A", ChecksumState.NotStored)], [], "", "" }
    };

    [AvaloniaTheory]
    [MemberData(nameof(Headers), DisableDiscoveryEnumeration = true)]
    public async Task Header_is_green_only_when_everything_was_compared(string what, SegmentReport[] segments, string[] missing, string text, string colour)
    {
        var window = await ShowAsync();
        window.ViewModel.Report = new BinReport { FileName = what, Recognised = true, Segments = segments, MissingSegments = missing };
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(text, Text(window, "ChecksumText"));
        var classes = Find<TextBlock>(window, "ChecksumText").Classes;
        Assert.Equal(colour, string.Join(" ", classes.Where(c => c is "ok" or "fail")));
        Assert.Equal(missing.Length > 0, window.GetVisualDescendants().OfType<TextBlock>()
            .Any(t => t.IsEffectivelyVisible && t.Text == "Defined for this platform but not found in the file: B"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Hidden_segment_shows_only_its_name_checksums_and_CVN()
    {
        var window = await ShowAsync();
        SegmentReport Make(bool hidden) => new()
        {
            Name = "A", Hidden = hidden, PartNumber = "12345678", Version = "AB", SegmentNumber = "7", Size = "100", Address = "0 - FF",
            ExtraInfo = "Extra: 1", Cvn = "BEEF", Checksum1 = new ChecksumReport { State = ChecksumState.Ok, Stored = "1111", Calculated = "1111" }
        };
        window.ViewModel.Report = new BinReport { FileName = "x.bin", Recognised = true, Segments = [Make(false), Make(true)] };
        Dispatcher.UIThread.RunJobs();
        var grid = Find<DataGrid>(window, "SegmentGrid");
        var shown = ((IEnumerable<SegmentRow>)grid.ItemsSource)
            .Select(row => string.Join("|", grid.Columns.Select(c => Cell(grid, row, (string)c.Header).Text ?? ""))).ToArray();
        Assert.Equal(["A|12345678|AB|7|OK  1111||BEEF||100|0 - FF|Extra: 1", "A||||OK  1111||BEEF||||"], shown);
        window.Close();
    }

    [Fact]
    public void Segments_the_engine_did_not_reach_are_named()
    {
        using var bin = engine.OpenSynthetic("p01-p59-good");
        bin.Pcm.segmentinfos[7] = null;
        var report = BinReport.Create(bin.Pcm);
        Assert.Equal([bin.Pcm.Segments[7].Name], report.MissingSegments);
        Assert.DoesNotContain(report.Segments, s => s.Name == bin.Pcm.Segments[7].Name);
    }

    // ---------------------------------------------------------------- damaged files

    /// <summary>This file ended the first preview: the part number of the OS segment points outside of the file.</summary>
    [AvaloniaFact]
    public async Task A_file_with_a_pointer_outside_of_it_still_opens()
    {
        using var bin = engine.OpenSynthetic("e38-good");
        byte[] data = File.ReadAllBytes(bin.Path);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0x10024), 0x00300000);
        File.WriteAllBytes(bin.Path, data);
        var window = await ShowAsync(bin.Path);
        var grid = Find<DataGrid>(window, "SegmentGrid");
        Assert.True(grid.IsEffectivelyVisible);
        Assert.Contains(window.ViewModel.Rows, r => (Cell(grid, ((IEnumerable<SegmentRow>)grid.ItemsSource).Single(x => x.Name == r.Name), "Details").Text ?? "").Contains("Could not be read completely"));
        Assert.Contains("fail", Find<TextBlock>(window, "ChecksumText").Classes);
        Assert.True(window.ViewModel.CanOpen);
        Screenshot(window, "damaged-pointer");
        window.Close();
    }

    // ---------------------------------------------------------------- startup problems

    [AvaloniaFact]
    public async Task Definitions_that_do_not_load_are_reported()
    {
        string folder = Repo.CreateDataFolder();
        async Task<(MainWindow, string)> StartIn(string dataFolder)
        {
            var window = new MainWindow();
            window.Show();
            await window.ViewModel.InitializeAsync(() => dataFolder);
            Dispatcher.UIThread.RunJobs();
            return (window, Text(window, "StatusText"));
        }
        try
        {
            string units = Path.Combine(folder, "XML", "Common", "units.xml"), rules = Path.Combine(folder, "XML", "Common", "autodetect.xml");
            Assert.True(File.Exists(units) && File.Exists(rules));
            byte[] shipped = File.ReadAllBytes(units);
            File.WriteAllText(units, "<broken");
            var (window, status) = await StartIn(folder);
            Assert.Equal("Files can be opened, but some definitions could not be loaded. The log has the reason.", status);
            Assert.Contains(LogOf(window), l => l.Contains("Error") && l.Contains("XML document"));
            Assert.True(window.ViewModel.CanOpen);
            window.Close();
            // The engine leaves a file it could not parse open until the garbage collector finds it, as the original does.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            File.WriteAllBytes(units, shipped);

            File.WriteAllText(Path.Combine(folder, "DB", "cvn.sqlite"), "not a database");
            (window, status) = await StartIn(folder);
            Assert.Equal("Files can be opened, but the list of stock files could not be loaded. The log has the reason.", status);
            Assert.Contains(LogOf(window), l => l.Contains("Cannot load the stock CVN database"));
            window.Close();

            File.WriteAllText(rules, "<broken");
            (window, status) = await StartIn(folder);
            Assert.Equal("The list of platforms (autodetect.xml) could not be loaded.", status);
            Assert.False(Find<Button>(window, "OpenButton").IsEffectivelyEnabled);
            await window.ViewModel.OpenAsync(Path.Combine(folder, "some.bin"));
            Assert.Equal("some.bin cannot be opened, because the definitions could not be loaded.", window.ViewModel.Status);
            window.Close();

            Directory.CreateDirectory(Path.Combine(folder, "empty"));
            (window, status) = await StartIn(Path.Combine(folder, "empty"));
            Assert.Contains("data files were not found", status);
            window.Close();
        }
        finally
        {
            HostServices.DataRoot = engine.DataFolder;
            Assert.Equal("", Upatcher.InitializeEngine());
            Directory.Delete(folder, true);
        }
    }

    // ---------------------------------------------------------------- questions from the engine

    [AvaloniaTheory]
    [InlineData(MessageBoxButtons.YesNo, "Yes", DialogResult.Yes)]
    [InlineData(MessageBoxButtons.YesNoCancel, "No", DialogResult.No)]
    [InlineData(MessageBoxButtons.YesNoCancel, null, DialogResult.Cancel)]
    [InlineData(MessageBoxButtons.OKCancel, "Cancel", DialogResult.Cancel)]
    public async Task Engine_questions_are_answered_with_the_clicked_button(MessageBoxButtons buttons, string? click, DialogResult expected)
    {
        var window = await ShowAsync();
        var answer = Task.Run(() => MessageBox.Show("Save before flashing?", "Save changes?", buttons, MessageBoxIcon.Question));
        await Until(() => window.OwnedWindows.Count == 1, "the question appears");
        Window dialog = window.OwnedWindows[0];
        Assert.Equal("Save changes?", dialog.Title);
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Save before flashing?");
        Assert.Equal("?", Text(dialog, "Symbol"));
        if (click == "Yes")
            Screenshot(dialog, "question");
        if (click == null)
            dialog.Close();
        else
            Click(dialog, dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, click)));
        await Until(() => answer.IsCompleted, "the answer arrives");
        Assert.Equal(expected, await answer);
        window.Close();
    }

    /// <summary>A .phz file with the same image for two controllers.</summary>
    private string TwoControllers(string bin)
    {
        string file = Path.Combine(engine.DataFolder, "bins", "two.phz");
        PhzFile.CreateNew(file, File.ReadAllBytes(bin), "12596857");
        using var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Update);
        var manifest = zip.GetEntry("manifest.json")!;
        JsonNode json;
        using (var stream = manifest.Open())
            json = JsonNode.Parse(stream)!;
        JsonNode second = json["controllers"]![0]!.DeepClone();
        second["id"] = 2;
        second["type"] = "TCM";
        json["controllers"]!.AsArray().Add(second);
        manifest.Delete();
        using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
            writer.Write(json.ToJsonString());
        var image = zip.Entries.Single(e => e.Name == "main.bin");
        using (var target = zip.CreateEntry(image.FullName.Replace("1", "2")).Open())
            target.Write(File.ReadAllBytes(bin));
        return file;
    }

    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("double-click")]
    [InlineData("keyboard")]
    [InlineData("cancel")]
    [InlineData("escape")]
    [InlineData("close")]
    [Trait("Parity", "form:frmSelectPhzController")]
    [Trait("Parity", "method:frmSelectPhzController.Accept()")]
    [Trait("Parity", "method:frmSelectPhzController.Select(PhzFile)")]
    [Trait("Parity", "method:frmSelectPhzController.ctor(PhzFile)")]
    [Trait("Parity", "action:frmSelectPhzController.ctor().btnOK.Click>lambda")]
    [Trait("Parity", "action:frmSelectPhzController.ctor().listControllers.DoubleClick>lambda")]
    public async Task File_with_two_controllers_asks_which_one_to_open(string how)
    {
        using var bin = engine.OpenSynthetic("e38-good");
        string phz = TwoControllers(bin.Path);
        var window = await ShowAsync(CopyOf(bin.Path, "before.bin"));
        var opening = window.ViewModel.OpenAsync(phz);
        await Until(() => window.OwnedWindows.Count == 1, "the question appears");
        Window dialog = window.OwnedWindows[0];
        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => (t.Text ?? "").StartsWith("two.phz holds more than one controller."));
        var grid = Find<DataGrid>(dialog, "ControllerGrid");
        Assert.Equal(["1||12596857|2,097,152", "2|TCM||12596857|2,097,152"], grid.ItemsSource.Cast<object>().Select(row =>
            string.Join("|", grid.Columns.Select(c => ((TextBlock)c.GetCellContent(row)!).Text))).Select(r => r.StartsWith("1||") ? r.Remove(2, 1) : r));
        Screenshot(dialog, "controllers");
        TextBlock second = (TextBlock)grid.Columns[3].GetCellContent(grid.ItemsSource.Cast<object>().Last())!;
        switch (how)
        {
            case "button":
                Click(dialog, second);
                Click(dialog, Find<Button>(dialog, "OpenButton"));
                break;
            case "double-click": Click(dialog, second, 2); break;
            case "keyboard":
                dialog.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                break;
            case "cancel": Click(dialog, Find<Button>(dialog, "CancelButton")); break;
            case "escape": dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); break;
            default: dialog.Close(); break;
        }
        bool choose = how is "button" or "double-click" or "keyboard";
        await Until(() => opening.IsCompleted, "the file is opened or left alone");
        Assert.Equal(choose ? "two.phz" : "before.bin", Text(window, "FileNameText"));
        Assert.Equal(choose ? "8 segments" : "two.phz was not opened: no controller was chosen.", Text(window, "StatusText"));
        Assert.Equal(choose, LogOf(window).Contains("PHZ: two.phz, controller 2, main image 2,097,152 bytes"));
        Assert.True(window.ViewModel.CanOpen);
        window.Close();
    }
}
