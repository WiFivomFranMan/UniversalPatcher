using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;
using Button = Avalonia.Controls.Button;
using CheckBox = Avalonia.Controls.CheckBox;
using TextBox = Avalonia.Controls.TextBox;

namespace UniversalPatcher.Tests;

/// <summary>Fixing checksums, saving, and choosing what to work on, all through the window.</summary>
[Collection(EngineCollection.Name)]
public sealed class EditingTests(EngineFixture engine) : WindowTest(engine), IDisposable
{
    private readonly EngineFixture engine = engine;

    public void Dispose()
    {
        Upatcher.AppSettings.DisableAutoFixChecksum = false;
        Upatcher.AppSettings.FileSelectionWindowSize = default;
        Upatcher.LastFolders.Clear();
        // With its subfolders: the tests run in another order on each machine, and must not see each other's files.
        Directory.Delete(Bins, true);
    }

    private string Bins => Directory.CreateDirectory(Path.Combine(engine.DataFolder, "bins")).FullName;
    private static string Hash(string file) => SegmentTests.Sha256(File.ReadAllBytes(file));
    /// <summary>What the original wrote when saving this sample: over itself with fixed checksums, or as .bin without.</summary>
    private static string Original(string name, string save) => SegmentTests.Lines(SegmentTests.Recorded(name).GetProperty("saves").GetProperty(save).GetProperty("file")).Single();

    /// <summary>Waits until the running job has ended with this result.</summary>
    private static Task Idle(MainWindow window, string status) =>
        Until(() => !window.ViewModel.IsBusy && window.ViewModel.Status == status, status, () => window.ViewModel.Status);

    // ---------------------------------------------------------------- fixing and saving

    [AvaloniaTheory]
    [InlineData("e38-badsum", "buttons")]
    [InlineData("p01-p59-badsum", "menu")]
    [InlineData("e55-badsum", "shortcut")]
    [Trait("Parity", "action:FrmPatcher.btnCheckSums.Click")]
    [Trait("Parity", "action:FrmPatcher.saveToolStripMenuItem.Click>saveToolStripMenuItem_Click_1")]
    [Trait("Parity", "method:FrmPatcher.btnSaveBin_Click(object,EventArgs)")]
    public async Task Fixed_file_is_written_only_when_it_is_saved(string name, string how)
    {
        using var bin = engine.OpenSynthetic(name);
        string before = Hash(bin.Path);
        var window = await ShowAsync(bin.Path);
        Assert.Contains("fail", Find<TextBlock>(window, "ChecksumText").Classes);
        Assert.False(Find<TextBlock>(window, "ModifiedText").IsEffectivelyVisible);

        if (how == "menu")
            ClickMenu(window, "ChecksumMenu", "FixItem");
        else
            Click(window, Find<Button>(window, "FixButton"));
        bool keyWrong = name == "p01-p59-badsum";   // The original does not fix that key either.
        await Idle(window, "Checksums fixed. Save the file to keep them." + (keyWrong ? " But the EEPROM key is still wrong, this does not fix it." : ""));
        Assert.Contains(keyWrong ? "fail" : "ok", Find<TextBlock>(window, "ChecksumText").Classes);
        Assert.StartsWith("Checksums match in ", Text(window, "ChecksumText"));
        Assert.True(Find<TextBlock>(window, "ModifiedText").IsEffectivelyVisible);
        Assert.Equal(name + ".bin* - Universal Patcher", window.Title);
        Assert.Equal(before, Hash(bin.Path));
        Assert.Contains(LogOf(window), l => l.EndsWith("[Fixed]"));
        Screenshot(window, "fixed-" + how);

        // Fixing again finds nothing to do, but the first fix is still not saved.
        await window.ViewModel.FixAsync();
        Assert.True(Find<TextBlock>(window, "ModifiedText").IsEffectivelyVisible);

        if (how == "menu")
            ClickMenu(window, "FileMenu", "SaveItem");
        else if (how == "shortcut")
            Shortcut(window, PhysicalKey.S);
        else
            Click(window, Find<Button>(window, "SaveButton"));
        await Idle(window, $"Saved {name}.bin.");
        Assert.Equal(Original(name, "inPlace"), Hash(bin.Path));
        Assert.False(Find<TextBlock>(window, "ModifiedText").IsEffectivelyVisible);
        Assert.Equal(name + ".bin - Universal Patcher", window.Title);

        Click(window, Find<Button>(window, "FixButton"));
        await Idle(window, keyWrong ? "Nothing was changed. But the EEPROM key is still wrong, this does not fix it." : "All checksums were already right.");
        window.Close();
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Checksums_that_cannot_be_calculated_are_left_alone_and_named()
    {
        using var bin = engine.OpenSynthetic("e39-noseek");
        var window = await ShowAsync(bin.Path);
        Click(window, Find<Button>(window, "FixButton"));
        // The original writes FFFF over three checksums here and calls that fixed.
        await Idle(window, "Nothing was changed. But 2 could not be calculated and were left alone.");
        var grid = Find<DataGrid>(window, "SegmentGrid");
        Assert.Contains("(cannot be checked)", Cell(grid, ((IEnumerable<SegmentRow>)grid.ItemsSource).Single(r => r.Name == "ENG extra2"), "Checksum 1").Text);
        Assert.Contains(LogOf(window), l => l == " Checksum 1: FE9A903B [Cannot be calculated, not changed]");
        Assert.False(window.ViewModel.IsModified);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Parity", "action:FrmPatcher.saveAsToolStripMenuItem.Click")]
    [Trait("Parity", "method:FrmPatcher.SaveBin()")]
    [Trait("Parity", "setting:DisableAutoFixChecksum")]
    [Trait("Parity", "control:frmMoreSettings.chkDisableAutoCS")]
    public async Task Save_as_fixes_checksums_unless_that_is_switched_off(bool fix)
    {
        using var bin = engine.OpenSynthetic("e38-badsum");
        string target = Path.Combine(Bins, "new name.bin");
        var window = await ShowAsync(bin.Path);
        string settings = Path.Combine(engine.DataFolder, "universalpatcher.xml");
        Assert.True(MenuItemOf(window, "FixWhenSavingItem").IsChecked);
        if (!fix)
        {
            ClickMenu(window, "ChecksumMenu", "FixWhenSavingItem");
            Assert.False(MenuItemOf(window, "FixWhenSavingItem").IsChecked);
            Assert.Contains("<DisableAutoFixChecksum>true</DisableAutoFixChecksum>", File.ReadAllText(settings));
        }

        // Cancelling first: nothing may change.
        window.Storage = FakeStorage.With(_ => [], out var picker);
        Shortcut(window, PhysicalKey.S, RawInputModifiers.Shift);
        await Until(() => picker.Asked != null && !window.ViewModel.IsBusy, "the file window is closed");
        Assert.Equal("8 segments", Text(window, "StatusText"));

        window.Storage = FakeStorage.With(_ => [target], out picker);
        if (fix)
            Shortcut(window, PhysicalKey.S, RawInputModifiers.Shift);
        else
            ClickMenu(window, "FileMenu", "SaveAsItem");
        await Idle(window, "Saved new name.bin.");
        var asked = (FilePickerSaveOptions)picker.Asked!;
        Assert.Equal(("e38-badsum.bin", "bin", true), (asked.SuggestedFileName, asked.DefaultExtension, asked.ShowOverwritePrompt));
        Assert.Equal(Original("e38-badsum", fix ? "inPlace" : "bin"), Hash(target));
        Assert.Equal(File.ReadAllBytes(bin.Path), engine.Build("e38-badsum"));
        Assert.Equal("new name.bin", Text(window, "FileNameText"));
        Assert.Equal(Bins, Helpers.GetLastFolder(Helpers.BinFilter));
        if (!fix)
        {
            ClickMenu(window, "ChecksumMenu", "FixWhenSavingItem");
            Assert.Contains("<DisableAutoFixChecksum>false</DisableAutoFixChecksum>", File.ReadAllText(settings));
        }
        window.Close();
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_failed_save_is_reported_and_the_file_stays_open_as_it_was()
    {
        using var bin = engine.OpenSynthetic("e38-badsum");
        var window = await ShowAsync(bin.Path);
        foreach (string target in new[] { Path.Combine(Bins, "copy.ols"), Path.Combine(Bins, "no such folder", "copy.bin") })
        {
            string file = Path.GetFileName(target);
            window.Storage = FakeStorage.With(_ => [target]);
            ClickMenu(window, "FileMenu", "SaveAsItem");
            await Idle(window, $"Could not save {file}. The log has the reason.");
            Assert.False(File.Exists(target));
            Assert.Equal("e38-badsum.bin", Text(window, "FileNameText"));
            // The checksums were fixed before writing failed.
            Assert.True(window.ViewModel.IsModified);
        }
        Assert.Contains(LogOf(window), l => l.Contains("Saving as .ols is not supported"));
        await CloseWithoutSaving(window);
    }

    [AvaloniaFact]
    public async Task Saving_a_partial_image_as_bin_points_to_the_warning()
    {
        using var cal = engine.OpenSynthetic("cal-e38");
        var window = await ShowAsync(cal.Path);
        string target = Path.Combine(Bins, "from cal.bin");
        window.Storage = FakeStorage.With(_ => [target]);
        ClickMenu(window, "FileMenu", "SaveAsItem");
        await Idle(window, "Saved from cal.bin. The log has a warning about this file.");
        Assert.Contains(LogOf(window), l => l.Contains("do not use it for a full flash write"));
        window.Close();
    }

    // ---------------------------------------------------------------- unsaved changes

    [AvaloniaTheory]
    [InlineData("Yes", false, true)]
    [InlineData("No", false, false)]
    [InlineData("Cancel", true, false)]
    [InlineData(null, true, false)]
    [Trait("Parity", "action:FrmPatcher.this.FormClosing")]
    public async Task Closing_asks_about_unsaved_changes(string? answer, bool staysOpen, bool saved)
    {
        using var bin = engine.OpenSynthetic("e38-badsum");
        string before = Hash(bin.Path);
        var window = await ShowAsync(bin.Path);
        await window.ViewModel.FixAsync();
        window.Close();
        window.Close();     // An impatient second click does not bring a second question.
        Assert.Contains("e38-badsum.bin has changes that are not saved. Save them now?", await Answer(window, answer));
        if (staysOpen)
        {
            await Task.Delay(200);
            await Idle(window, "Checksums fixed. Save the file to keep them.");
            Assert.Empty(window.OwnedWindows);
        }
        else
            await Until(() => !window.IsVisible, "the window closes");
        Assert.Equal(staysOpen, window.IsVisible);
        Assert.Equal(saved ? Original("e38-badsum", "inPlace") : before, Hash(bin.Path));
        if (staysOpen)
        {
            Assert.True(window.ViewModel.IsModified);
            await CloseWithoutSaving(window);
        }
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.this.FormClosing")]
    public async Task A_file_that_disappeared_can_be_saved_again()
    {
        using var bin = engine.OpenSynthetic("e38-good");
        var window = await ShowAsync(bin.Path);
        byte[] data = File.ReadAllBytes(bin.Path);
        File.Delete(bin.Path);
        window.Close();
        Assert.Contains("e38-good.bin is no longer in its folder. Save it there again?", await Answer(window, "Yes"));
        await Until(() => !window.IsVisible, "the window closes");
        Assert.Equal(data, File.ReadAllBytes(bin.Path));
    }

    [AvaloniaFact]
    public async Task When_saving_fails_the_window_stays_open()
    {
        using var bin = engine.OpenSynthetic("e38-badsum");
        string folder = Directory.CreateDirectory(Path.Combine(Bins, "stick")).FullName, file = Path.Combine(folder, "x.bin");
        File.Copy(bin.Path, file);
        var window = await ShowAsync(file);
        await window.ViewModel.FixAsync();
        Directory.Delete(folder, true);
        window.Close();
        await Answer(window, "Yes");
        await Until(() => window.ViewModel.Status == "Could not save x.bin. The log has the reason. ", "saving fails");
        Assert.True(window.IsVisible);

        await Opening(window, bin.Path, "Yes");
        Assert.Equal("Could not save x.bin. The log has the reason. e38-badsum.bin was not opened.", Text(window, "StatusText"));
        Assert.Equal("x.bin", Text(window, "FileNameText"));
        window.Close();
        await Answer(window, "No");
        await Until(() => !window.IsVisible, "the window closes");
    }

    private static async Task Opening(MainWindow window, string file, string answer, bool pick = false)
    {
        window.Storage = FakeStorage.With(_ => [file]);
        var opening = pick ? window.ViewModel.PickAndOpenAsync() : window.ViewModel.OpenAsync(file);
        await Answer(window, answer);
        await Until(() => opening.IsCompleted, "the other file is opened or not");
    }

    [AvaloniaTheory]
    [InlineData("Yes", false)]
    [InlineData("No", false)]
    [InlineData("Cancel", false)]
    [InlineData("Yes", true)]
    [InlineData("Cancel", true)]
    public async Task Opening_another_file_asks_about_unsaved_changes(string answer, bool pick)
    {
        using var bin = engine.OpenSynthetic("e38-badsum");
        string before = Hash(bin.Path), other = CopyOf(bin.Path, "other.bin");
        var window = await ShowAsync(bin.Path);
        await window.ViewModel.FixAsync();
        await Opening(window, other, answer, pick);
        Assert.Equal(answer == "Cancel" ? "e38-badsum.bin" : "other.bin", Text(window, "FileNameText"));
        Assert.Equal(answer == "Cancel" ? "other.bin was not opened." : "8 segments", Text(window, "StatusText"));
        Assert.Equal(answer == "Cancel", window.ViewModel.IsModified);
        Assert.Equal(answer == "Yes" ? Original("e38-badsum", "inPlace") : before, Hash(bin.Path));
        if (answer == "Cancel")
            await CloseWithoutSaving(window);
        window.Close();
        Assert.False(window.IsVisible);
    }

    // ---------------------------------------------------------------- choosing the config

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.chkAutodetect.CheckedChanged")]
    public async Task Without_autodetect_files_are_read_with_the_chosen_config()
    {
        using var bin = engine.OpenSynthetic("e38-good");
        var window = await ShowAsync(bin.Path);
        var box = Find<CheckBox>(window, "AutodetectBox");
        string[] Rows() => window.ViewModel.Rows.Select(r => string.Join("|", r.Name, r.PartNumber, r.Address, r.Checksum1.Text, r.Checksum2.Text)).ToArray();
        string[] detected = Rows();
        string right = window.ViewModel.Report!.Platform, folder = Path.Combine(engine.DataFolder, "XML", "Platforms");
        string Config(string name) => Directory.GetFiles(folder, name, SearchOption.AllDirectories).Single();

        window.Storage = FakeStorage.With(_ => [], out var picker);
        Click(window, box);
        await Until(() => picker.Asked != null && !window.ViewModel.IsBusy && box.IsChecked == true, "cancelling ticks the box again");
        var asked = (FilePickerOpenOptions)picker.Asked!;
        Assert.Equal("e38.xml", asked.SuggestedFileName, ignoreCase: true);
        Assert.Contains("*.xml", asked.FileTypeFilter![0].Patterns!);
        Assert.Equal("8 segments", Text(window, "StatusText"));

        window.Storage = FakeStorage.With(_ => [Config("e38.xml")]);
        Click(window, box);
        await Idle(window, "Files are now read with e38.xml. e38-good.bin: 8 segments");
        Assert.False(box.IsChecked);
        Assert.Equal(detected, Rows());
        Assert.Equal(right, window.ViewModel.Report!.Platform);

        Click(window, box);
        await Idle(window, "The type of a file is detected again. e38-good.bin: 8 segments");
        Assert.True(box.IsChecked);

        // Not a list of segments at all.
        window.Storage = FakeStorage.With(_ => [Path.Combine(engine.DataFolder, "XML", "Common", "units.xml")]);
        Click(window, box);
        await Idle(window, "Files are now read with units.xml. e38-good.bin: No segments could be read with this config");
        Assert.Contains("No segments could be read with the chosen config, units.xml.", Text(window, "NotRecognisedText"));
        Assert.True(Find<TextBlock>(window, "NotRecognisedText").IsEffectivelyVisible);
        Click(window, box);
        await Idle(window, "The type of a file is detected again. e38-good.bin: 8 segments");
        Assert.Equal(detected, Rows());
        window.Close();
    }

    // ---------------------------------------------------------------- file info

    [AvaloniaTheory]
    [InlineData("RangeItem", "Address", "chkRange")]
    [InlineData("SizeItem", "Size (hex)", "chkSize")]
    [InlineData("Checksum1Item", "Checksum 1", "chkCS1")]
    [InlineData("Checksum2Item", "Checksum 2", "chkCS2")]
    [Trait("Parity", "control:FrmPatcher.chkRange")]
    [Trait("Parity", "control:FrmPatcher.chkSize")]
    [Trait("Parity", "control:FrmPatcher.chkCS1")]
    [Trait("Parity", "control:FrmPatcher.chkCS2")]
    [Trait("Parity", "action:FrmPatcher.btnDisplayFileInfo.Click")]
    public async Task Info_switches_change_the_list_and_the_log_text(string item, string column, string original)
    {
        using var bin = engine.OpenSynthetic("e38-good");
        var window = await ShowAsync(bin.Path);
        var grid = Find<DataGrid>(window, "SegmentGrid");
        string[] items = ["RangeItem", "SizeItem", "Checksum1Item", "Checksum2Item"], columns = ["Address", "Size (hex)", "Checksum 1", "Checksum 2"];
        Assert.All(columns, c => Assert.True(grid.Columns.Single(g => (string)g.Header == c).IsVisible));
        foreach (string other in items.Where(i => i != item))
        {
            ClickMenu(window, "InfoMenu", other);
            Assert.False(MenuItemOf(window, other).IsChecked);
        }
        Assert.Equal([column], grid.Columns.Where(g => g.IsVisible).Select(g => (string)g.Header).Intersect(columns));

        int before = LogOf(window).Length;
        ClickMenu(window, "InfoMenu", "LogInfoItem");
        await Idle(window, "The file info is in the log.");
        string text = string.Join("\n", LogOf(window)[(before - 1)..]).TrimEnd('\n');
        Assert.Equal(SegmentTests.Recorded("e38-good").GetProperty("info").GetProperty(original).GetString(), SegmentTests.Sha256(System.Text.Encoding.UTF8.GetBytes(text)));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "control:FrmPatcher.chkExtra")]
    public async Task Extra_info_can_be_left_out()
    {
        using var bin = engine.OpenSynthetic("e38-good");
        var window = await ShowAsync(bin.Path);
        var grid = Find<DataGrid>(window, "SegmentGrid");
        string Details() => Cell(grid, ((IEnumerable<SegmentRow>)grid.ItemsSource).Single(r => r.Name == "EEPROM_DATA"), "Details").Text ?? "";
        Assert.Contains("PCM: 12546601", Details());
        Assert.Contains(LogOf(window), l => l == " PCM: 12546601");
        ClickMenu(window, "InfoMenu", "ExtraItem");
        Assert.DoesNotContain("PCM: 12546601", Details());
        int before = LogOf(window).Length;
        ClickMenu(window, "InfoMenu", "LogInfoItem");
        await Idle(window, "The file info is in the log.");
        Assert.DoesNotContain(LogOf(window)[before..], l => l == " PCM: 12546601");
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "control:FrmPatcher.txtResult")]
    public async Task Log_shows_bold_parts_and_can_be_copied_across_lines()
    {
        var window = await ShowAsync();
        var log = Find<LogView>(window, "LogText");
        int start = log.Document.TextLength;
        Helpers.Logger("one ", false);
        Helpers.LoggerBold("two", false);
        Helpers.Logger(" three");
        Helpers.Logger("four");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("one two three\nfour\n", log.Document.Text[start..]);
        window.CaptureRenderedFrame()?.Dispose();
        var line = log.TextArea.TextView.GetOrConstructVisualLine(log.Document.GetLineByOffset(start));
        Assert.Equal(["two"], line.Elements.Where(e => e.TextRunProperties.Typeface.Weight == Avalonia.Media.FontWeight.Bold)
            .Select(e => log.Document.GetText(line.FirstDocumentLine.Offset + e.RelativeTextOffset, e.DocumentLength)));

        log.Select(start + 4, "two three\nfour".Length);
        log.TextArea.Focus();
        Shortcut(window, PhysicalKey.C);
        Assert.Equal("two three\nfour", (await window.Clipboard!.TryGetTextAsync())?.ReplaceLineEndings("\n"));
        // As in the original, the user can write into the log.
        window.KeyTextInput("x");
        Assert.Equal("one x\n", log.Document.Text[start..]);
        Shortcut(window, PhysicalKey.Z);
        Assert.Equal("one two three\nfour\n", log.Document.Text[start..]);

        // A message of the window itself starts on a new line, also when the engine has not finished its line.
        Helpers.Logger("unfinished", false);
        window.ViewModel.Tell("a message");
        Dispatcher.UIThread.RunJobs();
        Assert.EndsWith("\nunfinished\na message\n", log.Document.Text);

        for (int i = 0; i < 500; i++)
            Helpers.Logger("line " + i);
        Dispatcher.UIThread.RunJobs();
        string[] visible = VisibleLog(window);
        Assert.Equal(["line 498", "line 499", ""], visible[^3..]);
        Assert.True(visible.Length >= 8, string.Join("\n", visible));
        window.Close();
    }

    // ---------------------------------------------------------------- several files

    private async Task<FileSelectionWindow> Choosing(MainWindow window, string menu, string item)
    {
        ClickMenu(window, menu, item);
        await Until(() => window.OwnedWindows.Count == 1, "the file selection opens");
        var selection = (FileSelectionWindow)window.OwnedWindows[0];
        await Listed(selection);
        return selection;
    }

    private static Task Listed(FileSelectionWindow window) => Until(() => window.Selection.Status != "Listing files…", "the files are listed");
    private static string[] Names(FileSelectionWindow window) => window.Selection.Files.Select(f => f.Name).ToArray();

    /// <summary>The names from top to bottom, as they are on screen.</summary>
    private static string[] Shown(FileSelectionWindow window) => Find<DataGrid>(window, "FileGrid").GetVisualDescendants().OfType<DataGridRow>()
        .Where(r => r.IsVisible).OrderBy(r => r.Bounds.Y).Select(r => ((FileItem)r.DataContext!).Name).ToArray();

    private static void Tick(FileSelectionWindow window, string name) =>
        Click(window, Find<DataGrid>(window, "FileGrid").GetVisualDescendants().OfType<DataGridRow>().Single(r => ((FileItem)r.DataContext!).Name == name)
            .GetVisualDescendants().OfType<CheckBox>().Single());

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.btnFixFilesChecksum.Click")]
    [Trait("Parity", "method:FrmPatcher.FixFileChecksum(string)")]
    [Trait("Parity", "action:frmFileSelection.btnOK.Click")]
    public async Task Chosen_files_are_fixed_in_place()
    {
        // The first is open in the window, the second is right already, the third is of no known type.
        string[] samples = ["e38-badsum", "p01-p59-badsum", "e55-badsum", "e38-good", "e39-noseek"];
        foreach (string name in samples)
            File.WriteAllBytes(Path.Combine(Bins, name + ".bin"), engine.Build(name));
        File.WriteAllBytes(Path.Combine(Bins, "unknown.bin"), new byte[1000]);
        File.WriteAllBytes(Path.Combine(Bins, "not chosen.bin"), engine.Build("e38-badsum"));
        Helpers.SetLastFolder(Helpers.BinFilter, Bins);
        DateTime right = File.GetLastWriteTimeUtc(Path.Combine(Bins, "e38-good.bin"));
        var window = await ShowAsync(Path.Combine(Bins, "e38-badsum.bin"));

        var selection = await Choosing(window, "ChecksumMenu", "FixFilesItem");
        Assert.Equal("Fix checksums!", Find<Button>(selection, "OkButton").Content);
        Assert.False(Find<Button>(selection, "OkButton").IsEffectivelyEnabled);
        Assert.Equal(Bins, Find<TextBox>(selection, "FolderBox").Text);
        Click(selection, Find<CheckBox>(selection, "SelectAllBox"));
        Assert.Equal("7 of 7 selected", Text(selection, "StatusText"));
        Tick(selection, "not chosen.bin");
        Assert.Equal("6 of 7 selected", Text(selection, "StatusText"));
        var sizes = Find<DataGrid>(selection, "FileGrid").Columns[3];
        Assert.All(selection.Selection.Files, f =>
        {
            var cell = (TextBlock)sizes.GetCellContent(f)!;
            Assert.Equal($"{f.Size:N0}", cell.Text);
            Assert.True(cell.TextLayout.WidthIncludingTrailingWhitespace <= cell.Bounds.Width, cell.Text + " is cut off");
        });
        Screenshot(selection, "select-files");
        Click(selection, Find<Button>(selection, "OkButton"));
        // Not completely: one has a wrong EEPROM key, which this does not fix, the other checksums that cannot be calculated.
        await Idle(window, "Fixed 2 files, 1 already right, 2 not completely fixed, 1 of an unknown type. The log has the details.");

        foreach (string name in samples[..4])
            Assert.Equal(Original(name, "inPlace"), Hash(Path.Combine(Bins, name + ".bin")));
        Assert.Equal(right, File.GetLastWriteTimeUtc(Path.Combine(Bins, "e38-good.bin")));
        Assert.Equal(engine.Build("e38-badsum"), File.ReadAllBytes(Path.Combine(Bins, "not chosen.bin")));
        Assert.Contains("[Checksums fixed]", LogOf(window));
        // The open file was one of them, so the window shows it as it is now.
        Assert.Contains("ok", Find<TextBlock>(window, "ChecksumText").Classes);
        Assert.False(window.ViewModel.IsModified);
        window.Close();
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Files_that_cannot_be_read_or_written_are_counted()
    {
        File.WriteAllBytes(Path.Combine(Bins, "locked.bin"), engine.Build("e38-badsum"));
        File.WriteAllBytes(Path.Combine(Bins, "fine.bin"), engine.Build("e38-badsum"));
        var window = await ShowAsync();
        using (var locked = new FileStream(Path.Combine(Bins, "locked.bin"), FileMode.Open, FileAccess.Read, OperatingSystem.IsWindows() ? FileShare.Read : FileShare.None))
            await window.ViewModel.FixFilesAsync([Path.Combine(Bins, "locked.bin"), Path.Combine(Bins, "missing.bin"), Path.Combine(Bins, "fine.bin")]);
        Assert.Equal("Fixed 1 file, 2 failed. The log has the details.", Text(window, "StatusText"));
        Assert.Equal(engine.Build("e38-badsum"), File.ReadAllBytes(Path.Combine(Bins, "locked.bin")));
        Assert.Equal(Original("e38-badsum", "inPlace"), Hash(Path.Combine(Bins, "fine.bin")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_file_that_cannot_be_read_back_does_not_stop_the_others()
    {
        // A .tun with a wrong checksum. Saving one logs a warning after writing, which is the moment to lock it, as a virus scanner might.
        string tun = Path.Combine(Bins, "locked.tun"), fine = Path.Combine(Bins, "fine.bin");
        using (var good = engine.OpenSynthetic("tun-one"))
        {
            var segment = good.Pcm.segmentAddressDatas[1].SegmentBlocks[0];
            good.Pcm.buf[(segment.Start + segment.End) / 2] ^= 0x55;
            Upatcher.AppSettings.DisableAutoFixChecksum = true;
            good.Pcm.SaveBin(tun);
            Upatcher.AppSettings.DisableAutoFixChecksum = false;
            Assert.Null(good.Pcm.SaveError);
        }
        File.WriteAllBytes(fine, engine.Build("e38-badsum"));
        var window = await ShowAsync();
        FileStream? locked = null;
        void Lock(object? sender, UPLogger.UPLogString e)
        {
            if (e.LogText.Contains("may not accept a modified .tun"))
                locked = new FileStream(tun, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        Helpers.uPLogger.UpLogUpdated += Lock;
        try { await window.ViewModel.FixFilesAsync([tun, fine]); }
        finally
        {
            Helpers.uPLogger.UpLogUpdated -= Lock;
            locked?.Dispose();
        }
        Assert.NotNull(locked);
        Assert.Equal("Fixed 1 file, 1 failed. The log has the details.", Text(window, "StatusText"));
        Assert.Contains(LogOf(window), l => l.StartsWith("locked.tun: "));
        Assert.Equal(Original("e38-badsum", "inPlace"), Hash(fine));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Fixing_files_leaves_the_changes_of_the_open_one_alone()
    {
        using var bin = engine.OpenSynthetic("e38-badsum");
        var window = await ShowAsync(bin.Path);
        await window.ViewModel.FixAsync();
        await window.ViewModel.FixFilesAsync([bin.Path]);
        Assert.Equal("Fixed 1 file.", Text(window, "StatusText"));
        Assert.Equal(Original("e38-badsum", "inPlace"), Hash(bin.Path));
        Assert.True(window.ViewModel.IsModified);
        await CloseWithoutSaving(window);
    }

    [AvaloniaFact]
    public async Task Fixing_files_detects_their_type_also_without_autodetect()
    {
        string file = Path.Combine(Bins, "other type.bin");
        File.WriteAllBytes(file, engine.Build("p01-p59-badsum"));
        var window = await ShowAsync();
        window.Storage = FakeStorage.With(_ => [Directory.GetFiles(Path.Combine(engine.DataFolder, "XML", "Platforms"), "e38.xml", SearchOption.AllDirectories).Single()]);
        await window.ViewModel.SetAutodetectAsync(false);
        Assert.Equal("Files are now read with e38.xml.", Text(window, "StatusText"));
        await window.ViewModel.FixFilesAsync([file]);
        Assert.Equal(Original("p01-p59-badsum", "inPlace"), Hash(file));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Closing_the_window_stops_after_the_current_file()
    {
        var files = Enumerable.Range(0, 60).Select(i => Path.Combine(Bins, $"{i:00}.bin")).ToList();
        foreach (string file in files)
            File.WriteAllBytes(file, engine.Build("e38-badsum"));
        var window = await ShowAsync();
        bool asked = false, stayedOpen = false;
        window.ViewModel.PropertyChanged += (_, _) =>
        {
            // Looking at the status every now and then would miss a file that is done quickly.
            if (asked || !window.ViewModel.Status.StartsWith("File 3 of 60"))
                return;
            asked = true;
            window.Close();
            stayedOpen = window.IsVisible;
        };
        var fixing = window.ViewModel.FixFilesAsync(files);
        await Until(() => asked, "the third file is being fixed", () => window.ViewModel.Status);
        Assert.True(stayedOpen);
        await Until(() => !window.IsVisible, "the window closes");
        Assert.True(fixing.IsCompleted);
        int written = files.Count(f => Hash(f) == Original("e38-badsum", "inPlace")), untouched = files.Count(f => File.ReadAllBytes(f).AsSpan().SequenceEqual(engine.Build("e38-badsum")));
        Assert.InRange(written, 3, 59);
        Assert.Equal(60, written + untouched);
    }

    [AvaloniaFact]
    [Trait("Parity", "action:FrmPatcher.btnLoadFolder.Click")]
    public async Task Info_of_chosen_files_goes_to_the_log()
    {
        foreach (string name in new[] { "e38-good", "p01-p59-badsum" })
            File.WriteAllBytes(Path.Combine(Bins, name + ".bin"), engine.Build(name));
        Helpers.SetLastFolder(Helpers.BinFilter, engine.DataFolder);
        var window = await ShowAsync();
        var selection = await Choosing(window, "InfoMenu", "LogInfoOfFilesItem");
        await selection.Selection.LoadAsync(Bins);
        Assert.Equal("OK", Find<Button>(selection, "OkButton").Content);
        Click(selection, Find<CheckBox>(selection, "SelectAllBox"));
        Click(selection, Find<Button>(selection, "OkButton"));
        await Idle(window, "The info of 2 files is in the log.");
        string log = string.Join("\n", LogOf(window));
        foreach (string name in new[] { "e38-good", "p01-p59-badsum" })
            Assert.Contains(string.Join("\n", SegmentTests.Lines(SegmentTests.Recorded(name).GetProperty("info").GetProperty("all"))), log);
        Assert.Contains("[Done]", LogOf(window));
        Assert.Equal(Bins, Helpers.GetLastFolder(Helpers.BinFilter));

        await window.ViewModel.InfoOfFilesToLogAsync([Path.Combine(Bins, "e38-good.bin"), Path.Combine(Bins, "missing.bin")]);
        Assert.Equal("The info of 1 file is in the log. 1 could not be read.", Text(window, "StatusText"));
        Assert.Equal("No file open", Text(window, "FileNameText"));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Parity", "action:frmFileSelection.btnBrowse.Click")]
    [Trait("Parity", "action:frmFileSelection.txtFolder.KeyDown")]
    [Trait("Parity", "action:frmFileSelection.chkSubfolders.CheckedChanged")]
    [Trait("Parity", "action:frmFileSelection.chkIncludeCustomFileTypes.CheckedChanged")]
    [Trait("Parity", "action:frmFileSelection.chkSelectAll.CheckedChanged")]
    [Trait("Parity", "action:frmFileSelection.listFiles.ColumnClick")]
    [Trait("Parity", "action:frmFileSelection.this.Load")]
    [Trait("Parity", "action:frmFileSelection.this.FormClosing")]
    [Trait("Parity", "method:frmFileSelection.LoadFiles(string)")]
    [Trait("Parity", "setting:FileSelectionWindowSize")]
    [Trait("Parity", "setting:FileSelectionWindowLocation")]
    [Trait("Parity", "setting:FileSelectionWindowState")]
    [Trait("Parity", "engine:ListViewColumnSorter")]
    [Trait("Parity", "engine:ListViewColumnSorter.MyComparer")]
    [Trait("Parity", "method:frmFileSelection.ctor()")]
    public async Task File_selection_lists_filters_sorts_and_remembers()
    {
        Upatcher.AppSettings.MainWindowPersistence = true;
        string sub = Directory.CreateDirectory(Path.Combine(Bins, "sub")).FullName;
        void Put(string name, int size) => File.WriteAllBytes(Path.Combine(Bins, name), new byte[size]);
        Put("b.bin", 9);
        Put("a.BIN", 100);
        Put("c.bin", 20);
        Put("d.hex", 5);
        Put("e.txt", 5);
        Put(Path.Combine("sub", "f.bin"), 7);
        var window = await ShowAsync();
        Upatcher.LastFolders.Clear();
        var types = Upatcher.fileTypeList;
        Upatcher.fileTypeList = [new Upatcher.FileType { Description = "HEX files", Extension = "*.hex" }];
        try
        {
            var selection = await Choosing(window, "ChecksumMenu", "FixFilesItem");
            Assert.Equal(engine.DataFolder, Find<TextBox>(selection, "FolderBox").Text);
            Assert.Equal("No files of this type here", Text(selection, "StatusText"));

            // Browse
            selection.Storage = FakeStorage.With(_ => [], out var picker);
            Click(selection, Find<Button>(selection, "BrowseButton"));
            await Until(() => picker.Asked is FolderPickerOpenOptions, "the folder window was shown");
            Assert.Equal(engine.DataFolder, selection.Selection.Folder);
            selection.Storage = FakeStorage.With(_ => [Bins]);
            Click(selection, Find<Button>(selection, "BrowseButton"));
            await Until(() => selection.Selection.Files.Count > 0, "the files are listed");
            Assert.Equal(["a.BIN", "b.bin", "c.bin", "d.hex"], Names(selection));

            // Custom types and subfolders
            Click(selection, Find<CheckBox>(selection, "CustomTypesBox"));
            await Listed(selection);
            Assert.Equal(["a.BIN", "b.bin", "c.bin"], Names(selection));
            Click(selection, Find<CheckBox>(selection, "SubfoldersBox"));
            await Listed(selection);
            Assert.Equal(["a.BIN", "b.bin", "c.bin", "f.bin"], Names(selection));

            // Sorting by size, then the other way round
            var header = Find<DataGrid>(selection, "FileGrid").GetVisualDescendants().OfType<DataGridColumnHeader>().Single(h => Equals(h.Content, "Size"));
            Click(selection, header);
            Assert.Equal(["f.bin", "b.bin", "c.bin", "a.BIN"], Shown(selection));
            Click(selection, header);
            Assert.Equal(["a.BIN", "c.bin", "b.bin", "f.bin"], Shown(selection));

            // Ticking: all, none, and rows with the space bar
            var all = Find<CheckBox>(selection, "SelectAllBox");
            Click(selection, all);
            Assert.Equal(4, selection.Selection.Checked.Count);
            Click(selection, all);
            Assert.Empty(selection.Selection.Checked);
            Assert.False(Find<Button>(selection, "OkButton").IsEffectivelyEnabled);
            var grid = Find<DataGrid>(selection, "FileGrid");
            Click(selection, (Avalonia.Visual)grid.Columns[1].GetCellContent(selection.Selection.Files[1])!);
            selection.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal([Path.Combine(Bins, "b.bin")], selection.Selection.Checked);
            selection.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Empty(selection.Selection.Checked);
            Click(selection, all);

            // Typing a folder. The ticks do not go along.
            var box = Find<TextBox>(selection, "FolderBox");
            box.Focus();
            box.Text = sub;
            selection.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await Until(() => selection.Selection.Folder == sub, "the other folder is listed");
            await Listed(selection);
            Assert.Equal(["f.bin"], Names(selection));
            Assert.Empty(selection.Selection.Checked);
            Assert.False(all.IsChecked);
            box.Text = Path.Combine(Bins, "nowhere");
            selection.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await Until(() => selection.Selection.Folder.EndsWith("nowhere"), "the missing folder is tried");
            await Listed(selection);
            Assert.Contains("nowhere", Text(selection, "StatusText"));

            // Cancel does nothing, but the window keeps its size.
            (selection.Width, selection.Height, selection.Position) = (700, 480, new Avalonia.PixelPoint(25, 35));
            Dispatcher.UIThread.RunJobs();
            Click(selection, Find<Button>(selection, "CancelButton"));
            await Until(() => window.OwnedWindows.Count == 0, "the file selection closes");
            Assert.Equal("Ready", Text(window, "StatusText"));
            Assert.Equal("", Helpers.GetLastFolder(Helpers.BinFilter));
            Assert.Contains("<Width>700</Width>", File.ReadAllText(Path.Combine(engine.DataFolder, "universalpatcher.xml")));
            selection = await Choosing(window, "ChecksumMenu", "FixFilesItem");
            Assert.Equal((700, 480, new Avalonia.PixelPoint(25, 35)), (selection.ClientSize.Width, selection.ClientSize.Height, selection.Position));
            selection.WindowState = WindowState.Maximized;
            Dispatcher.UIThread.RunJobs();
            selection.Close();
            await Until(() => window.OwnedWindows.Count == 0, "the file selection closes");
            Assert.Equal("", Upatcher.LoadSettings());
            Assert.Equal((new System.Drawing.Size(700, 480), new System.Drawing.Point(25, 35), System.Windows.Forms.FormWindowState.Maximized),
                (Upatcher.AppSettings.FileSelectionWindowSize, Upatcher.AppSettings.FileSelectionWindowLocation, Upatcher.AppSettings.FileSelectionWindowState));
            selection = await Choosing(window, "ChecksumMenu", "FixFilesItem");
            Assert.Equal(WindowState.Maximized, selection.WindowState);
            selection.Close();
            window.Close();
        }
        finally
        {
            Upatcher.fileTypeList = types;
            Directory.Delete(sub, true);
        }
    }

    [AvaloniaFact]
    public async Task Only_the_last_folder_counts_when_listing_takes_long()
    {
        string sub = Directory.CreateDirectory(Path.Combine(Bins, "sub")).FullName;
        File.WriteAllBytes(Path.Combine(sub, "small.bin"), new byte[1]);
        for (int i = 0; i < 3000; i++)
            File.WriteAllBytes(Path.Combine(Bins, i + ".bin"), []);
        var selection = new FileSelection();
        await Task.WhenAll(selection.LoadAsync(Bins), selection.LoadAsync(sub));
        Assert.Equal(["small.bin"], selection.Files.Select(f => f.Name));
        Assert.Equal("0 of 1 selected", selection.Status);
    }

    // ---------------------------------------------------------------- filters and definition files

    [Fact]
    [Trait("Parity", "format:filter/BinFilter")]
    public void File_windows_get_the_types_of_the_original_filters()
    {
        var types = FilePicker.FileTypes(Helpers.BinFilter, false);
        Assert.Equal(["BIN files (*.bin;*.phz;*.cal;*.tun;*.ols)", "All files (*.*)"], types.Select(t => t.Name));
        Assert.Equal(["*.bin", "*.phz", "*.cal", "*.tun", "*.ols"], types[0].Patterns);
        Assert.Equal(["*"], types[1].Patterns);
        Assert.Equal(["*.bin", "*.phz", "*.cal", "*.tun", "*.ols", "*.BIN", "*.PHZ", "*.CAL", "*.TUN", "*.OLS"], FilePicker.FileTypes(Helpers.BinFilter, true)[0].Patterns);
        Assert.Empty(FilePicker.FileTypes("", false));
    }

    /// <summary>Every definition file that comes with the program, read and written again: nothing in it may get lost.</summary>
    [Theory]
    [InlineData(typeof(List<SegmentConfig>), "ArrayOfSegmentConfig", 50, "")]
    [InlineData(typeof(List<SegmentSeek>), "ArrayOfSegmentSeek", 5, "")]
    [InlineData(typeof(List<Upatcher.DetectRule>), "ArrayOfDetectRule", 1, "")]
    [InlineData(typeof(List<PcmFile.osAddresses>), "ArrayOfOsAddresses", 1, "")]
    [InlineData(typeof(PcmPlatform), "PcmPlatform", 5, "XdfPluginId")]
    [Trait("Parity", "format:ext/xml")]
    [Trait("Parity", "format:xml/List<SegmentConfig>")]
    [Trait("Parity", "format:xml/List<SegmentSeek>")]
    [Trait("Parity", "format:xml/List<DetectRule>")]
    [Trait("Parity", "format:xml/List<osAddresses>")]
    [Trait("Parity", "format:xml/PcmPlatform")]
    public void Shipped_definitions_are_read_completely(Type type, string root, int atLeast, string unknownToTheOriginal)
    {
        var serializer = new XmlSerializer(type);
        var problems = new List<string>();
        int files = 0;
        var unknown = new SortedSet<string>();
        serializer.UnknownElement += (_, e) => unknown.Add(e.Element.LocalName);
        serializer.UnknownAttribute += (_, e) => unknown.Add(e.Attr.LocalName);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Repo.Root, "XML"), "*.xml", SearchOption.AllDirectories))
        {
            System.Xml.Linq.XDocument shipped;
            try { shipped = System.Xml.Linq.XDocument.Load(file); }
            catch (System.Xml.XmlException) { continue; }   // A file name instead of XML: "use that one".
            if (!string.Equals(shipped.Root!.Name.LocalName, root, StringComparison.OrdinalIgnoreCase))
                continue;
            files++;
            var written = new System.Xml.Linq.XDocument();
            using (var reader = shipped.CreateReader())
            using (var writer = written.CreateWriter())
                serializer.Serialize(writer, serializer.Deserialize(reader));
            // Elements with a value, by path. Empty ones and defaults may come and go.
            static Dictionary<string, string> Values(System.Xml.Linq.XDocument xml) => xml.Descendants().Where(e => !e.HasElements && e.Value.Trim() != "")
                .GroupBy(e => string.Join("/", e.AncestorsAndSelf().Reverse().Select(a => $"{a.Name.LocalName}[{a.ElementsBeforeSelf(a.Name).Count()}]")))
                .ToDictionary(g => g.Key, g => g.First().Value.Trim());
            var got = Values(written);
            foreach (var (path, value) in Values(shipped))
                if ((!got.TryGetValue(path, out string? now) || now != value) && !unknown.Contains(Regex.Match(path, @"(\w+)\[\d+\]$").Groups[1].Value))
                    problems.Add($"{Path.GetFileName(file)} {path}: \"{value}\" became \"{now}\"");
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Take(20)));
        Assert.True(files >= atLeast, $"Only {files} files of this type");
        // Written by a newer or older version. These classes are the original's own, so it ignores the same ones.
        Assert.Equal(unknownToTheOriginal, string.Join(",", unknown));
    }
}
