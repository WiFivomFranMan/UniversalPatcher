using System.Globalization;
using System.Xml.Linq;
using System.Xml.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;
using Button = Avalonia.Controls.Button;
using CheckBox = Avalonia.Controls.CheckBox;
using Control = Avalonia.Controls.Control;
using FontStyles = System.Drawing.FontStyle;
using GraphicsUnit = System.Drawing.GraphicsUnit;
using Keys = System.Windows.Forms.Keys;
using TextBox = Avalonia.Controls.TextBox;

namespace UniversalPatcher.Tests;

/// <summary>The settings windows and the choosers of fonts and colours, driven as a user would.</summary>
[Collection(EngineCollection.Name)]
public sealed class SettingsWindowTests : WindowTest, IDisposable
{
    private readonly Window owner = new() { Width = 400, Height = 300 };
    private readonly string settingsFile, foldersFile;
    private readonly Dictionary<string, byte[]?> filesBefore;
    private readonly CultureInfo culture = CultureInfo.CurrentCulture;

    public SettingsWindowTests(EngineFixture engine) : base(engine)
    {
        settingsFile = Path.Combine(engine.DataFolder, "universalpatcher.xml");
        foldersFile = XmlPaths.Get("lastfolders.xml");
        filesBefore = new[] { settingsFile, foldersFile }.ToDictionary(f => f, f => File.Exists(f) ? File.ReadAllBytes(f) : null);
        owner.Show();
    }

    public void Dispose()
    {
        owner.Close();
        CultureInfo.CurrentCulture = culture;
        Upatcher.LastFolders.Clear();
        Upatcher.RedoLog.Clear();
        foreach (var (file, bytes) in filesBefore)
            if (bytes != null)
                File.WriteAllBytes(file, bytes);
            else
                File.Delete(file);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The window that a call has just opened on top of another one.</summary>
    private static async Task<T> Opened<T>(Window over) where T : Window
    {
        await Until(() => over.OwnedWindows.Count == 1, "a window opens");
        Dispatcher.UIThread.RunJobs();
        return Assert.IsType<T>(over.OwnedWindows[0]);
    }

    /// <summary>What a window gave back. It must have closed by now.</summary>
    private static async Task<T> Result<T>(Task<T> answer)
    {
        await Until(() => answer.IsCompleted, "the window closes");
        return await answer;
    }

    private static void ClickOn(Window window, Control target)
    {
        target.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Click(window, target);
    }

    private static void ClickOn(Window window, string name) => ClickOn(window, Find<Control>(window, name));

    private static void Press(Window window, PhysicalKey key, RawInputModifiers more = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, more);
        if (window.IsVisible)   // Enter and Escape can close it.
            window.KeyReleaseQwerty(key, more);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Clicks into a field and types over what is there.</summary>
    private static void Enter(Window window, Control field, string text)
    {
        ClickOn(window, field as TextBox ?? field.GetVisualDescendants().OfType<TextBox>().First());
        Shortcut(window, PhysicalKey.A);
        if (text == "")
            Press(window, PhysicalKey.Delete);
        else
            window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Choose(Window window, ComboBox list, string item)
    {
        ClickOn(window, list);
        Assert.True(list.IsDropDownOpen);
        int index = list.Items.IndexOf(item);
        Assert.True(index >= 0, item + " is not in the list");
        list.ScrollIntoView(index);
        Dispatcher.UIThread.RunJobs();
        var line = list.ContainerFromIndex(index)!;
        Click(TopLevel.GetTopLevel(line)!, line);
        Assert.False(list.IsDropDownOpen);
    }

    private static XElement Xml(UpatcherSettings settings)
    {
        using var text = new StringWriter();
        new XmlSerializer(typeof(UpatcherSettings)).Serialize(text, settings);
        return XElement.Parse(text.ToString());
    }

    /// <summary>Settings in which every number and text of the windows differs from the default, and yes and no are the other way round.</summary>
    private static UpatcherSettings Unusual() => new()
    {
        keyPressWait100ms = 7, TunerMinTableEquivalency = 81, TableEditorMinOtherEquivalency = 62, SplashShowTime = 9, MultitableChars = "# %",
        FlashApp = "flash.exe", FLashParams = "-w $file", LoggerExternalApp = "logger.exe", TunerUnitSystem = UnitSystemSelection.Metric,
        DisableAutoFixChecksum = true, RequireValidVerForStock = false, AutomaticOpenImportedFile = true, TunerShowUnitsImperial = false,
        TunerShowUnitsMetric = false, TunerShowUnitsUndefined = false, xdfImportUseTableName = true, LoggerUseIntegrated = false,
        ConfirmProgramExit = false, TunerUseSessionTabs = true, TableCellMouseHover = true, TunerXYSwapWideTables = true,
        TunerColorsMin = "#010203", TunerColorsMid1 = "Navy", TunerColorsMid2 = "#070809", TunerColorsMax = "White",
        RecentBinFiles = ["one.bin", "two.bin"]
    };

    /// <summary>Stores the settings as the program does, loads them again, and compares both with what they were before.</summary>
    private void AssertOnlyChanged(UpatcherSettings before, UpatcherSettings? after, params (string Name, string? Value)[] changes)
    {
        Assert.NotNull(after);
        after.Save();
        UpatcherSettings loaded;
        using (var file = File.OpenRead(settingsFile))
            loaded = (UpatcherSettings)new XmlSerializer(typeof(UpatcherSettings)).Deserialize(file)!;
        var expected = Xml(before).Elements().ToDictionary(e => e.Name.LocalName, e => e.ToString());
        var found = Xml(loaded).Elements().ToDictionary(e => e.Name.LocalName, e => e);
        var different = expected.Keys.Union(found.Keys).Where(n => expected.GetValueOrDefault(n) != found.GetValueOrDefault(n)?.ToString());
        Assert.Equal(changes.Select(c => c.Name).Order(), different.Order());
        foreach (var (name, value) in changes)
            Assert.Equal(value, found.GetValueOrDefault(name)?.Value);
    }

    // ---------------------------------------------------------------- settings

    private async Task<(MoreSettingsWindow Window, Task<UpatcherSettings?> Answer)> OpenSettings(UpatcherSettings settings)
    {
        var answer = MoreSettingsWindow.AskAsync(owner, settings);
        return (await Opened<MoreSettingsWindow>(owner), answer);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Parity", "form:frmMoreSettings")]
    [Trait("Parity", "action:frmMoreSettings.chkXdfUseTableName.CheckedChanged")]
    [Trait("Parity", "action:frmMoreSettings.chkXySwapWideTables.CheckedChanged")]
    [Trait("Parity", "control:frmMoreSettings.chkAutoOpenImportedFile")]
    [Trait("Parity", "control:frmMoreSettings.chkConfirmExit")]
    [Trait("Parity", "control:frmMoreSettings.chkDisableAutoCS")]
    [Trait("Parity", "control:frmMoreSettings.chkDisplayImperial")]
    [Trait("Parity", "control:frmMoreSettings.chkDisplayMetric")]
    [Trait("Parity", "control:frmMoreSettings.chkDisplayUndefined")]
    [Trait("Parity", "control:frmMoreSettings.chkRequireValidVerForStock")]
    [Trait("Parity", "control:frmMoreSettings.chkUseIntegratedLogger")]
    [Trait("Parity", "control:frmMoreSettings.chkUseTunerMain")]
    [Trait("Parity", "control:frmMoreSettings.chkeShowCellInfo")]
    public async Task Each_box_of_the_settings_belongs_to_one_setting(bool usual)
    {
        var boxes = new (string Box, string Setting)[]
        {
            ("ValidVersionBox", "RequireValidVerForStock"), ("UndefinedBox", "TunerShowUnitsUndefined"), ("ImperialBox", "TunerShowUnitsImperial"),
            ("MetricBox", "TunerShowUnitsMetric"), ("IntegratedLoggerBox", "LoggerUseIntegrated"), ("DisableFixBox", "DisableAutoFixChecksum"),
            ("ConfirmExitBox", "ConfirmProgramExit"), ("CellInfoBox", "TableCellMouseHover"), ("XySwapBox", "TunerXYSwapWideTables"),
            ("OpenImportedBox", "AutomaticOpenImportedFile"), ("XdfTableNameBox", "xdfImportUseTableName"), ("SessionTabsBox", "TunerUseSessionTabs")
        };
        foreach (var (box, setting) in boxes)
        {
            var before = usual ? new UpatcherSettings() : Unusual();
            bool was = (bool)typeof(UpatcherSettings).GetProperty(setting)!.GetValue(before)!;
            var (window, answer) = await OpenSettings(before);
            // All of them show what is set, not only the one at hand.
            Assert.All(boxes, b => Assert.Equal((bool)typeof(UpatcherSettings).GetProperty(b.Setting)!.GetValue(before)!, Find<CheckBox>(window, b.Box).IsChecked));
            ClickOn(window, box);
            ClickOn(window, "OkButton");
            AssertOnlyChanged(before, await Result(answer), (setting, was ? "false" : "true"));
            Assert.Equal(was, typeof(UpatcherSettings).GetProperty(setting)!.GetValue(before));
        }
    }

    [AvaloniaFact]
    [Trait("Parity", "action:frmMoreSettings.btnOK.Click")]
    [Trait("Parity", "action:frmMoreSettings.this.Load>frmTunerSettings_Load")]
    [Trait("Parity", "method:frmMoreSettings.ctor()")]
    [Trait("Parity", "control:frmMoreSettings.comboUnitSystem")]
    [Trait("Parity", "control:frmMoreSettings.numKeypressWait")]
    [Trait("Parity", "control:frmMoreSettings.numSplashTime")]
    [Trait("Parity", "control:frmMoreSettings.numTunerMinEqOther")]
    [Trait("Parity", "control:frmMoreSettings.numTunerTableMinEquivalency")]
    [Trait("Parity", "control:frmMoreSettings.txtExternalLogger")]
    [Trait("Parity", "control:frmMoreSettings.txtFlashApp")]
    [Trait("Parity", "control:frmMoreSettings.txtFlashParams")]
    [Trait("Parity", "control:frmMoreSettings.txtMultitableChars")]
    public async Task Numbers_and_texts_of_the_settings_are_shown_and_changed()
    {
        var before = Unusual();
        var (window, answer) = await OpenSettings(before);
        Screenshot(window, "settings-light");
        window.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "settings-dark");
        string Shown(string name) => Find<Control>(window, name) switch { TextBox t => t.Text!, NumericUpDown n => n.GetVisualDescendants().OfType<TextBox>().First().Text!, var other => (string)((ComboBox)other).SelectedItem! };
        string[] fields = ["KeypressWaitBox", "TableNamesBox", "TablePropertiesBox", "SplashTimeBox", "MultitableCharsBox", "FlashAppBox", "FlashParamsBox", "ExternalLoggerBox", "UnitSystemBox"];
        Assert.Equal(["7", "81", "62", "9", "# %", "flash.exe", "-w $file", "logger.exe", "Metric"], fields.Select(Shown));

        string[] typed = ["12", "0", "100", "3600", ". _", "/opt/flash tool", "--file=$file", "other"];
        Choose(window, Find<ComboBox>(window, "UnitSystemBox"), "Imperial");
        foreach (var (field, text) in fields.Zip(typed))
            Enter(window, Find<Control>(window, field), text);
        Assert.Equal([.. typed, "Imperial"], fields.Select(Shown));
        Press(window, PhysicalKey.Enter);
        AssertOnlyChanged(before, await Result(answer), ("keyPressWait100ms", "12"), ("TunerMinTableEquivalency", "0"), ("TableEditorMinOtherEquivalency", "100"),
            ("SplashShowTime", "3600"), ("MultitableChars", ". _"), ("FlashApp", "/opt/flash tool"), ("FLashParams", "--file=$file"), ("LoggerExternalApp", "other"), ("TunerUnitSystem", "Imperial"));

        // Nothing touched, nothing changed. The original always switches the integrated logger on here, and refuses numbers above 100.
        before.TunerMinTableEquivalency = 150;
        before.SplashShowTime = 20000;
        before.keyPressWait100ms = -1;
        before.LoggerExternalApp = null;
        string[] outside = ["KeypressWaitBox", "TableNamesBox", "SplashTimeBox"];
        foreach (string field in outside)
        {
            (window, answer) = await OpenSettings(before);
            Assert.Equal(["-1", "150", "20000"], outside.Select(Shown));
            ClickOn(window, Find<Control>(window, field).GetVisualDescendants().OfType<TextBox>().First());
            Press(window, PhysicalKey.Enter);
            AssertOnlyChanged(before, await Result(answer));
        }
        (window, answer) = await OpenSettings(before);
        ClickOn(window, Find<Control>(window, "TableNamesBox").GetVisualDescendants().OfType<TextBox>().First());
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("149", Shown("TableNamesBox"));
        window.Close();
        Assert.Null(await Result(answer));
    }

    [AvaloniaFact]
    public async Task Number_fields_take_digits_in_their_range_and_are_never_empty()
    {
        var before = Unusual();
        var (window, answer) = await OpenSettings(before);
        Enter(window, Find<Control>(window, "TableNamesBox"), "");
        Press(window, PhysicalKey.Enter);
        Assert.True(window.IsVisible);
        Assert.Equal("A number is missing.", Text(window, "MessageText"));
        Assert.True(Find<NumericUpDown>(window, "TableNamesBox").IsKeyboardFocusWithin);
        foreach (string key in new[] { "5", "x", ".", "6" })
            window.KeyTextInput(key);
        Enter(window, Find<Control>(window, "TablePropertiesBox"), "500");
        Enter(window, Find<Control>(window, "KeypressWaitBox"), "-3");
        // The buttons come after the last field.
        Find<Control>(window, "MultitableCharsBox").Focus();
        Press(window, PhysicalKey.Tab);
        Assert.True(Find<Button>(window, "CancelButton").IsFocused);
        Press(window, PhysicalKey.Tab);
        Press(window, PhysicalKey.Enter);
        AssertOnlyChanged(before, await Result(answer), ("TunerMinTableEquivalency", "56"), ("TableEditorMinOtherEquivalency", "100"), ("keyPressWait100ms", "0"));
    }

    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("escape")]
    [InlineData("close")]
    public async Task Cancelled_settings_change_nothing(string how)
    {
        var before = Unusual();
        string was = Xml(before).ToString();
        var (window, answer) = await OpenSettings(before);
        ClickOn(window, "MetricBox");
        Enter(window, Find<Control>(window, "FlashParamsBox"), "changed");
        await PickColor(window, "ColorMinButton", "#FF8800");
        if (how == "button")
            ClickOn(window, "CancelButton");
        else if (how == "escape")
            Press(window, PhysicalKey.Escape);
        else
            window.Close();
        Assert.Null(await Result(answer));
        Assert.Equal(was, Xml(before).ToString());
    }

    /// <summary>Opens the colour window with a button and types a colour there.</summary>
    private static async Task PickColor(Window window, string button, string hex)
    {
        ClickOn(window, button);
        var dialog = await Opened<ColorDialog>(window);
        TypeColor(dialog, hex);
        ClickOn(dialog, "OkButton");
        await Until(() => window.OwnedWindows.Count == 0, "the colour window closes");
    }

    private static void TypeColor(Window dialog, string hex)
    {
        ClickOn(dialog, dialog.GetVisualDescendants().OfType<TabItem>().Last());
        Enter(dialog, Find<TextBox>(dialog, "PART_HexTextBox"), hex.TrimStart('#'));
    }

    [AvaloniaFact]
    [Trait("Parity", "action:frmMoreSettings.btnColorMax.Click")]
    [Trait("Parity", "action:frmMoreSettings.btnColorMid1.Click>btnColorMid_Click")]
    [Trait("Parity", "action:frmMoreSettings.btnColorMid2.Click")]
    [Trait("Parity", "action:frmMoreSettings.btnColorMin.Click")]
    public async Task Each_colour_button_changes_and_shows_its_own_colour()
    {
        var before = Unusual();
        before.TunerColorsMax = "not a colour";
        string[] buttons = ["ColorMinButton", "ColorMid1Button", "ColorMid2Button", "ColorMaxButton"];
        var (window, answer) = await OpenSettings(before);
        string[] Shown() => buttons.Select(b => (Find<Button>(window, b).GetLogicalDescendants().OfType<Border>().Single().Background as ISolidColorBrush)?.Color.ToString() ?? "none").ToArray();
        // Colour names of Avalonia, whatever the settings call them.
        string[] colours = ["#ff010203", "Navy", "#ff070809", "none"];
        Assert.Equal(colours, Shown());
        string[] picked = ["#102030", "#405060", "#708090", "#FFFFFF"];
        for (int i = 0; i < 4; i++)
        {
            await PickColor(window, buttons[i], picked[i]);
            colours[i] = Color.Parse(picked[i]).ToString();
            Assert.Equal(colours, Shown());
        }
        Screenshot(window, "settings-colours");
        ClickOn(window, "OkButton");
        AssertOnlyChanged(before, await Result(answer), ("TunerColorsMin", "#102030"), ("TunerColorsMid1", "#405060"), ("TunerColorsMid2", "SlateGray"), ("TunerColorsMax", "White"));
    }

    [AvaloniaFact]
    public async Task A_colour_that_stays_the_same_keeps_its_text()
    {
        var before = Unusual();
        before.TunerColorsMin = "#FF0000";
        var (window, answer) = await OpenSettings(before);
        ClickOn(window, "ColorMinButton");
        ClickOn(await Opened<ColorDialog>(window), "OkButton");
        await Until(() => window.OwnedWindows.Count == 0, "the colour window closes");
        ClickOn(window, "OkButton");
        AssertOnlyChanged(before, await Result(answer));    // Not "Red".
    }

    [AvaloniaFact]
    [Trait("Parity", "action:frmMoreSettings.btnBrowseApp.Click")]
    public async Task Flash_program_is_chosen_with_the_file_window()
    {
        var before = Unusual();
        var (window, answer) = await OpenSettings(before);
        window.Storage = FakeStorage.With(_ => [], out var picker);
        ClickOn(window, "BrowseButton");
        await Until(() => picker.Asked != null, "the file window opens");
        Assert.Equal("flash.exe", Find<TextBox>(window, "FlashAppBox").Text);

        string program = Path.Combine(Engine.DataFolder, "PcmHammer.exe");
        window.Storage = FakeStorage.With(_ => [program], out picker);
        ClickOn(window, "BrowseButton");
        await Until(() => Find<TextBox>(window, "FlashAppBox").Text == program, "the chosen program is shown");
        var asked = Assert.IsType<FilePickerOpenOptions>(picker.Asked);
        Assert.Equal("Select flash application", asked.Title);
        Assert.False(asked.AllowMultiple);
        // Programs have no extension on other systems.
        Assert.Equal(OperatingSystem.IsWindows() ? ["*.exe", "*"] : ["*"], asked.FileTypeFilter!.SelectMany(t => t.Patterns!));

        // The next time it starts in the same folder.
        window.Storage = FakeStorage.With(_ => [program], out picker);
        ClickOn(window, "BrowseButton");
        await Until(() => picker.Asked != null, "the file window opens");
        Assert.Equal(new Uri(Engine.DataFolder).LocalPath, ((FilePickerOpenOptions)picker.Asked!).SuggestedStartLocation!.Path.LocalPath);

        window.Storage = FakeStorage.With(_ => throw new InvalidOperationException("no such service"));
        ClickOn(window, "BrowseButton");
        await Until(() => Text(window, "MessageText") != "", "the message appears");
        Assert.Equal("The file window could not be opened: no such service", Text(window, "MessageText"));
        ClickOn(window, "OkButton");
        AssertOnlyChanged(before, await Result(answer), ("FlashApp", program));
    }

    // ---------------------------------------------------------------- all settings

    private async Task<(PropertyWindow Window, Task<bool> Answer)> OpenProperties(object target, bool canReset = false, string filter = "")
    {
        var answer = PropertyWindow.AskAsync(owner, target, "All settings", canReset, filter);
        return (await Opened<PropertyWindow>(owner), answer);
    }

    private static List<PropertyRow> Rows(PropertyWindow window) => ((IEnumerable<PropertyRow>)Find<DataGrid>(window, "PropertyGrid").ItemsSource).ToList();
    private static PropertyRow Row(PropertyWindow window, string name) => Rows(window).Single(r => r.Name == name);

    /// <summary>What a row has in one of its columns.</summary>
    private static T Field<T>(PropertyWindow window, string name, int column = 2) where T : Control
    {
        var grid = Find<DataGrid>(window, "PropertyGrid");
        var row = Row(window, name);
        grid.ScrollIntoView(row, grid.Columns[column]);
        Dispatcher.UIThread.RunJobs();
        return grid.Columns[column].GetCellContent(row)!.GetSelfAndVisualDescendants().OfType<T>().First();
    }

    private static void Type(PropertyWindow window, string name, string text) => Enter(window, Field<TextBox>(window, name), text);

    private static void Select(PropertyWindow window, params string[] names)
    {
        foreach (string name in names)
        {
            var cell = Field<TextBlock>(window, name, 0);
            Point centre = cell.TranslatePoint(new Point(10, cell.Bounds.Height / 2), window)!.Value;
            var more = name == names[0] ? RawInputModifiers.None : OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            window.MouseDown(centre, MouseButton.Left, more);
            window.MouseUp(centre, MouseButton.Left, more);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Opens the menu of the list with the right mouse button on a control, and gives one of its items.</summary>
    private static MenuItem OpenMenu(PropertyWindow window, Control on, string item)
    {
        Point centre = on.TranslatePoint(new Point(10, on.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Right);
        window.MouseUp(centre, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        var target = window.FindControl<MenuItem>(item)!;
        Assert.True(target.IsEffectivelyVisible, "the menu did not open");
        return target;
    }

    private static void ClickValueMenu(PropertyWindow window, Control on, string item)
    {
        var target = OpenMenu(window, on, item);
        Assert.True(target.IsEffectivelyEnabled, item + " is switched off");
        Click(TopLevel.GetTopLevel(target)!, target);
    }

    private static bool[] MenuState(PropertyWindow window, Control on)
    {
        OpenMenu(window, on, "CutItem");
        var state = new[] { "CutItem", "CopyItem", "PasteItem", "ResetItem", "FontItem" }.Select(n => window.FindControl<MenuItem>(n)!.IsEffectivelyEnabled).ToArray();
        window.FindControl<MenuItem>("CutItem")!.FindLogicalAncestorOfType<ContextMenu>()!.Close();
        Dispatcher.UIThread.RunJobs();
        return state;
    }

    [AvaloniaFact]
    [Trait("Parity", "form:frmPropertyEditor")]
    [Trait("Parity", "action:frmPropertyEditor.this.Load>frmClassEditor_Load")]
    [Trait("Parity", "method:frmPropertyEditor.ctor()")]
    [Trait("Parity", "method:frmPropertyEditor.LoadObject(object,string)")]
    [Trait("Parity", "method:frmPropertyEditor.SetCellValue(object,PropertyInfo,int)")]
    [Trait("Parity", "action:frmPropertyEditor.txtFilter.KeyPress")]
    [Trait("Parity", "action:frmPropertyEditor.dataGridView1.DataError")]
    public async Task All_properties_are_listed_and_filtered_by_name()
    {
        var settings = Unusual();
        settings.LoggerStartKey = Keys.Control | Keys.F4;
        settings.MainWindowSize = new System.Drawing.Size(800, 600);
        settings.MainWindowLocation = new System.Drawing.Point(-5, 7);
        var (window, answer) = await OpenProperties(settings);
        Assert.Equal("All settings", window.Title);
        Assert.Equal(typeof(UpatcherSettings).GetProperties().Select(p => p.Name), Rows(window).Select(r => r.Name));
        Screenshot(window, "properties-light");
        (string Name, string Type, string Value)[] some =
        [
            ("OpenInStartup", "choice", "Launcher"), ("SuppressAfter", "whole number", "10"), ("MainWindowSize", "size", "800, 600"), ("MainWindowLocation", "position", "-5, 7"),
            ("TunerColorsMin", "text", "#010203"), ("RecentBinFiles", "list", "one.bin; two.bin"), ("LoggerStartKey", "choice", (Keys.Control | Keys.F4).ToString()),
            ("WBCanAfrFactor", "number", (0.01).ToString()), ("TunerHexWindowFont", "font", "Consolas;8;Regular")
        ];
        foreach (var (name, type, value) in some)
        {
            Assert.Equal(name, Field<TextBlock>(window, name, 0).Text);
            Assert.Equal(type, Field<TextBlock>(window, name, 1).Text);
            Assert.Equal(value, Field<Control>(window, name).GetSelfAndVisualDescendants().Select(c => c switch { TextBox t => t.Text, ComboBox c1 => (string?)c1.SelectedItem, TextBlock { Classes: var k } t when k.Contains("fixed") => t.Text, _ => null }).First(t => t != null));
        }
        Assert.False(Field<CheckBox>(window, "ConfirmProgramExit").IsChecked);
        Assert.True(Field<CheckBox>(window, "TunerUseSessionTabs").IsChecked);

        Enter(window, Find<TextBox>(window, "FilterBox"), "FONT");
        Assert.Equal(["TableEditorFont", "TableExplorerFont", "PatcherLogFont", "DebugFont", "LoggerConsoleFont", "TunerHexWindowFont"], Rows(window).Select(r => r.Name));
        window.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "properties-dark");
        Enter(window, Find<TextBox>(window, "FilterBox"), "no such name");
        Assert.Empty(Rows(window));
        Enter(window, Find<TextBox>(window, "FilterBox"), "");

        // Rows are used again for other properties while scrolling. No value may get lost on the way.
        foreach (string name in new[] { "SerialServerPort", "OpenInStartup", "TunerHexWindowFont", "LoggerStartKey", "SuppressAfter" })
            Field<Control>(window, name);
        Assert.DoesNotContain(Rows(window), r => r.IsChanged);
        var before = Xml(settings);
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        Assert.Equal(before.ToString(), Xml(settings).ToString());
        Assert.Empty(Upatcher.RedoLog);

        (window, answer) = await OpenProperties(settings, filter: "timeout");
        Assert.Equal("timeout", Find<TextBox>(window, "FilterBox").Text);
        Assert.All(Rows(window), r => Assert.StartsWith("Timeout", r.Name));
        Assert.Equal(14, Rows(window).Count);
        window.Close();
        Assert.False(await Result(answer));
    }

    [AvaloniaFact]
    [Trait("Parity", "action:frmPropertyEditor.btnOK.Click")]
    [Trait("Parity", "method:frmPropertyEditor.GetUnambiguousProperty(object,string,BindingFlags)")]
    [Trait("Parity", "method:frmPropertyEditor.GetUnambiguousProperty(Type,string,BindingFlags)")]
    public async Task Every_kind_of_value_can_be_changed_and_stored()
    {
        var before = Unusual();
        var settings = before.ShallowCopy();
        var (window, answer) = await OpenProperties(settings);
        ClickOn(window, Field<CheckBox>(window, "DebugOn"));
        Choose(window, Field<ComboBox>(window, "OpenInStartup"), "Patcher");
        Choose(window, Field<ComboBox>(window, "LoggerStartKey"), "F12");
        Type(window, "MainWindowSize", "1024, 768");
        Type(window, "MainWindowLocation", "-10,20");
        Type(window, "LoggerCanPcmAddress", "65535");
        Type(window, "WBCanAfrFactor", (0.25).ToString());
        Type(window, "TunerColorsMin", "Tomato");
        Type(window, "LoggerLogSeparator", ";");
        Type(window, "MultitableChars", "");
        Type(window, "DebugFont", $"Courier New;{10.5};Bold, Italic");
        // Typed and put back is not a change.
        Type(window, "SuppressAfter", "11");
        Type(window, "SuppressAfter", "10");
        // Changes hidden by the filter count as well. In the original the filter throws them away.
        Enter(window, Find<TextBox>(window, "FilterBox"), "wbdebug");
        ClickOn(window, Field<CheckBox>(window, "WBDebug"));
        Assert.Equal(Xml(before).ToString(), Xml(settings).ToString());
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        AssertOnlyChanged(before, settings, ("DebugOn", "true"), ("OpenInStartup", "Patcher"), ("LoggerStartKey", "F12"), ("MainWindowSize", "1024768"), ("MainWindowLocation", "-1020"),
            ("LoggerCanPcmAddress", "65535"), ("WBCanAfrFactor", "0.25"), ("TunerColorsMin", "Tomato"), ("LoggerLogSeparator", ";"), ("MultitableChars", ""),
            ("DebugFont", "Courier NewPoint10.5Bold Italic"), ("WBDebug", "true"));

        // The list of changes, which the original's Tuner can undo.
        Assert.Equal(12, Upatcher.RedoLog.Count);
        var change = Upatcher.RedoLog.Single(r => r.Property == "LoggerCanPcmAddress");
        Assert.Equal(("All settings", "Patcher", ReDo.RedoAction.Edit, (object)(ushort)2016, (object)ushort.MaxValue), (change.Collection, change.ItemName, change.Action, change.OldValue, change.NewValue));
        Assert.Same(settings, change.Obj);
    }

    [AvaloniaTheory]
    [InlineData("LoggerCanPcmAddress", "65536", "It must be a whole number from 0 to 65535.")]
    [InlineData("LoggerRetryCount", "three", "It must be a whole number from -2147483648 to 2147483647.")]
    [InlineData("LoggerRetryCount", "", "It must be a whole number from -2147483648 to 2147483647.")]
    [InlineData("WBCanAfrFactor", "0,5", "It must be a number such as 0.5.")]
    [InlineData("WBCanAfrFactor", "0.5", "It must be a number such as 0,5.", "de-DE")]
    [InlineData("MainWindowSize", "800", "It must be two whole numbers such as 800, 600.")]
    [InlineData("DebugFont", "Consolas", "It must be a name, a size and a style, such as Consolas;8.5;Bold.")]
    [InlineData("DebugFont", "Consolas;0;Bold", "It must be a name, a size and a style, such as Consolas;8.5;Bold.")]
    [InlineData("DebugFont", "Consolas;8;Fat", "It must be a name, a size and a style, such as Consolas;8.5;Bold.")]
    public async Task A_value_that_cannot_be_used_is_named_and_nothing_is_changed(string name, string wrong, string reason, string language = "en-US")
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
        var before = Unusual();
        var settings = before.ShallowCopy();
        var (window, answer) = await OpenProperties(settings);
        ClickOn(window, Field<CheckBox>(window, "DebugOn"));
        string right = Field<TextBox>(window, name).Text!;
        Type(window, name, wrong);
        Assert.Contains("wrong", Field<TextBox>(window, name).Classes);
        Enter(window, Find<TextBox>(window, "FilterBox"), "timeout");
        ClickOn(window, "OkButton");

        Assert.True(window.IsVisible);
        Assert.Equal($"{name}: \"{wrong}\" cannot be used. {reason}", Text(window, "MessageText"));
        Assert.Equal(Xml(before).ToString(), Xml(settings).ToString());
        // It is shown, and ready to be corrected.
        Assert.True(Field<TextBox>(window, name).IsFocused);
        if (wrong == "65536")
            Screenshot(window, "properties-wrong");
        Shortcut(window, PhysicalKey.A);
        window.KeyTextInput(right);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", Text(window, "MessageText"));
        Assert.DoesNotContain("wrong", Field<TextBox>(window, name).Classes);
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        AssertOnlyChanged(before, settings, ("DebugOn", "true"));
    }

    [AvaloniaFact]
    public async Task Numbers_are_written_the_way_the_computer_is_set()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        var before = Unusual();
        var settings = before.ShallowCopy();
        var (window, answer) = await OpenProperties(settings);
        Assert.Equal("0,01", Field<TextBox>(window, "WBCanAfrFactor").Text);
        Type(window, "WBCanAfrFactor", "0,125");
        Type(window, "DebugFont", "Consolas;8,25;Bold");
        Type(window, "MainWindowSize", "10, 20");
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        AssertOnlyChanged(before, settings, ("WBCanAfrFactor", "0.125"), ("DebugFont", "ConsolasPoint8.25Bold"), ("MainWindowSize", "1020"));
    }

    public class Base { public string Shared { get; set; } = "base"; }

    /// <summary>What other objects can have: names that occur twice, values nobody may set, numbers that may be missing.</summary>
    public sealed class Other : Base
    {
        private int picky = 1;
        public string First { get; set; } = "a";
        public new int Shared { get; set; } = 5;
        public int Picky { get => picky; set => picky = value < 10 ? value : throw new ArgumentException("Too much for this one."); }
        public int? Maybe { get; set; } = 3;
        public FontStyles? MaybeStyle { get; set; }
        public DateTime When { get; set; } = new(2026, 5, 4);
        public System.Drawing.Color Paint { get; set; } = System.Drawing.Color.Red;
        public byte Small { get; set; } = 1;
        public SerializableFont? NoFont { get; set; }
        public string? Nothing { get; set; }
        public Keys Shortcut { get; set; } = Keys.Control | Keys.F4;
        public object Anything { get; set; } = new();
        public static decimal Common { get; set; } = 1.5m;
        public string Fixed => "always " + First;
        public string Broken => throw new InvalidOperationException("not now");
        public int this[int index] => index;
        public string Last { get; set; } = "z";
    }

    [AvaloniaFact]
    [Trait("Parity", "method:frmPropertyEditor.GetUnambiguousProperty(object,string,BindingFlags)")]
    [Trait("Parity", "method:frmPropertyEditor.GetUnambiguousProperty(Type,string,BindingFlags)")]
    public async Task Other_objects_can_be_edited_and_are_never_half_changed()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        Other.Common = 1.5m;
        var other = new Other();
        var (window, answer) = await OpenProperties(other);
        Assert.Equal(["First", "Shared", "Picky", "Maybe", "MaybeStyle", "When", "Paint", "Small", "NoFont", "Nothing", "Shortcut", "Anything", "Fixed", "Broken", "Last", "Common"], Rows(window).Select(r => r.Name).OrderBy(n => n == "Common"));
        Assert.Equal("whole number", Field<TextBlock>(window, "Shared", 1).Text);
        Assert.Equal("always a", Field<TextBlock>(window, "Fixed").Text);
        Assert.Equal("(cannot be read: not now)", Field<TextBlock>(window, "Broken").Text);
        Assert.Contains("fixed", Field<TextBlock>(window, "Anything").Classes);
        Type(window, "First", "b");
        Type(window, "Shared", "6");
        Type(window, "Picky", "12");
        Type(window, "Maybe", "");
        Type(window, "MaybeStyle", "bold");
        Type(window, "When", "2027-01-02");
        Type(window, "Paint", "Blue");
        Type(window, "Small", "200");
        Type(window, "Common", "2.5");
        Type(window, "Last", "y");
        ClickOn(window, "OkButton");
        Assert.Equal("Picky: Too much for this one.", Text(window, "MessageText"));
        Assert.Equal(("a", 5, 1, 3, "z", 1.5m), (other.First, other.Shared, other.Picky, other.Maybe, other.Last, Other.Common));
        Assert.Empty(Upatcher.RedoLog);
        Assert.True(Field<TextBox>(window, "Picky").IsFocused);

        Type(window, "Picky", "9");
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        Assert.Equal(("b", 6, "base", 9, "y", 2.5m), (other.First, other.Shared, ((Base)other).Shared, other.Picky, other.Last, Other.Common));
        Assert.Equal((null, FontStyles.Bold, new DateTime(2027, 1, 2), System.Drawing.Color.Blue, (byte)200, null, null), (other.Maybe, other.MaybeStyle, other.When, other.Paint, other.Small, other.NoFont, other.Nothing));
        Assert.Equal(10, Upatcher.RedoLog.Count);
        Assert.All(Upatcher.RedoLog, r => Assert.Equal("b", r.ItemName));
        Other.Common = 1.5m;
    }

    [AvaloniaTheory]
    [InlineData("menu")]
    [InlineData("keys")]
    [Trait("Parity", "action:frmPropertyEditor.contextMenuStrip1.Opening")]
    [Trait("Parity", "action:frmPropertyEditor.copyToolStripMenuItem.Click")]
    [Trait("Parity", "action:frmPropertyEditor.cutToolStripMenuItem.Click")]
    [Trait("Parity", "action:frmPropertyEditor.pasteToolStripMenuItem.Click")]
    [Trait("Parity", "method:frmPropertyEditor.ClipBoardValues(string)")]
    [Trait("Parity", "method:frmPropertyEditor.CopyToClipboard()")]
    [Trait("Parity", "method:frmPropertyEditor.GetStartCell(DataGridView)")]
    [Trait("Parity", "method:frmPropertyEditor.PasteClipboardValue()")]
    public async Task Values_are_cut_copied_and_pasted(string how)
    {
        var before = Unusual();
        var settings = before.ShallowCopy();
        var (window, answer) = await OpenProperties(settings);
        var clipboard = window.Clipboard!;
        void Do(string item, PhysicalKey key, string on)
        {
            if (how == "menu")
                ClickValueMenu(window, Field<TextBlock>(window, on, 0), item);
            else
                Shortcut(window, key);
        }
        async Task Copied(string expected) => Assert.Equal(expected, await clipboard.TryGetTextAsync());
        async Task Paste(string text, string on)
        {
            await clipboard.SetTextAsync(text);
            Do("PasteItem", PhysicalKey.V, on);
        }

        // From the bottom up: they still come out in the order of the list.
        Select(window, "MainWindowSize", "MainWindowPersistence", "AutorefreshFileinfo", "OpenInStartup");
        Do("CopyItem", PhysicalKey.C, "OpenInStartup");
        await Copied("Launcher\r\nTrue\r\nTrue\r\n0, 0");
        Assert.DoesNotContain(Rows(window), r => r.IsChanged);

        // Lines go into one row each. The original keeps the end of a line in the text, and empties the row after the last one.
        Select(window, "FlashApp");
        await Paste("tool.exe\r\n--write\tmore\r\n", "FlashApp");
        Assert.Equal(["tool.exe", "--write", "False"], new[] { "FlashApp", "FLashParams", "LoggerUseIntegrated" }.Select(n => Row(window, n).Text));
        // It starts at the first selected row, whichever was clicked first.
        Select(window, "DebugOn", "AutorefreshCVNlist");
        await Paste("false\ntrue", "DebugOn");
        Assert.False(Field<CheckBox>(window, "DebugOn").IsChecked);
        Assert.True(Field<CheckBox>(window, "AutorefreshCVNlist").IsChecked);
        Select(window, "AutorefreshCVNlist", "DebugOn");
        await Paste("true\nFALSE", "DebugOn");
        Assert.True(Field<CheckBox>(window, "DebugOn").IsChecked);
        Assert.False(Field<CheckBox>(window, "AutorefreshCVNlist").IsChecked);
        Select(window, "OpenInStartup");
        await Paste("tuner", "OpenInStartup");
        Assert.Equal("Tuner", Field<ComboBox>(window, "OpenInStartup").SelectedItem);

        // One wrong line, and nothing is pasted.
        Select(window, "SplashShowTime");
        await Paste("8\nperhaps", "SplashShowTime");
        Assert.Equal("Nothing was pasted. xdfImportUseTableName: \"perhaps\" cannot be used. It must be True or False.", Text(window, "MessageText"));
        Assert.Equal("9", Row(window, "SplashShowTime").Text);
        Select(window, "RecentBinFiles");
        await Paste("three.bin", "RecentBinFiles");
        Assert.Equal("Nothing was pasted. RecentBinFiles cannot be changed here.", Text(window, "MessageText"));

        // The last row takes the first line, and there is no place for the others.
        Select(window, "TunerHexWindowFont");
        await Paste($"Arial;9;Italic\nmore\nlines", "TunerHexWindowFont");
        Assert.Equal("Arial;9;Italic", Row(window, "TunerHexWindowFont").Text);

        Select(window, "LoggerExternalApp", "LoggerUseIntegrated");
        Do("CutItem", PhysicalKey.X, "LoggerExternalApp");
        await Copied("False\r\nlogger.exe");
        Assert.Equal(["", "False"], new[] { "LoggerExternalApp", "LoggerUseIntegrated" }.Select(n => Row(window, n).Text));
        Assert.Equal("Only copied, because it cannot be empty: LoggerUseIntegrated", Text(window, "MessageText"));

        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        AssertOnlyChanged(before, settings, ("FlashApp", "tool.exe"), ("FLashParams", "--write"), ("AutorefreshCVNlist", "false"), ("DebugOn", "true"), ("OpenInStartup", "Tuner"),
            ("TunerHexWindowFont", "ArialPoint9Italic"), ("LoggerExternalApp", ""));
    }

    [AvaloniaFact]
    public async Task Keys_work_on_the_text_while_one_is_edited()
    {
        var (window, answer) = await OpenProperties(Unusual(), filter: "flash");
        await window.Clipboard!.SetTextAsync("XY");
        Enter(window, Field<TextBox>(window, "FlashApp"), "abc");
        Press(window, PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Shortcut(window, PhysicalKey.V);
        Assert.Equal("abXY", Row(window, "FlashApp").Text);
        // The menu of the list appears on the text too, and works on the whole value.
        ClickValueMenu(window, Field<TextBox>(window, "FlashApp"), "CopyItem");
        Assert.Equal("abXY", await window.Clipboard!.TryGetTextAsync());
        window.Close();
        Assert.False(await Result(answer));
    }

    [AvaloniaFact]
    [Trait("Parity", "action:frmPropertyEditor.contextMenuStrip1.Opening")]
    [Trait("Parity", "action:frmPropertyEditor.resetToDefaultValueToolStripMenuItem.Click")]
    public async Task Selected_values_go_back_to_their_defaults()
    {
        var before = Unusual();
        before.MainWindowSize = new System.Drawing.Size(1, 2);
        before.WorkingMode = 2;
        var settings = before.ShallowCopy();
        var (window, answer) = await OpenProperties(settings, canReset: true);
        Assert.Equal([true, true, true, true, false], MenuState(window, Field<TextBlock>(window, "OpenInStartup", 0)));
        Type(window, "WorkingMode", "wrong");
        Select(window, "MainWindowSize", "WorkingMode", "RecentBinFiles", "TunerColorsMid1", "LoggerExternalApp", "LoggerUseIntegrated");
        ClickValueMenu(window, Field<TextBlock>(window, "LoggerUseIntegrated", 0), "ResetItem");
        Assert.True(Field<CheckBox>(window, "LoggerUseIntegrated").IsChecked);
        Assert.Equal("0", Field<TextBox>(window, "WorkingMode").Text);
        Assert.Equal(["one.bin", "two.bin"], settings.RecentBinFiles);
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        AssertOnlyChanged(before, settings, ("MainWindowSize", "00"), ("WorkingMode", "0"), ("RecentBinFiles", ""), ("TunerColorsMid1", "#FFFF1A"), ("LoggerExternalApp", null), ("LoggerUseIntegrated", "true"));
        // Both settings had the same list, and only one of them was reset.
        Assert.Equal(["one.bin", "two.bin"], before.RecentBinFiles);

        (window, answer) = await OpenProperties(settings);
        Assert.Equal([true, true, true, false, false], MenuState(window, Field<TextBlock>(window, "OpenInStartup", 0)));
        Assert.Equal([true, true, true, false, true], MenuState(window, Field<TextBox>(window, "DebugFont")));
        window.Close();
        await Result(answer);
    }

    [AvaloniaTheory]
    [InlineData("menu")]
    [InlineData("button")]
    [Trait("Parity", "action:frmPropertyEditor.fontToolStripMenuItem.Click")]
    public async Task Font_of_a_setting_is_chosen_in_the_font_window(string how)
    {
        var before = Unusual();
        before.DebugFont = new SerializableFont($"No such font;{12.5};Bold");
        var settings = before.ShallowCopy();
        var (window, answer) = await OpenProperties(settings, filter: "font");
        async Task<FontDialog> Open()
        {
            if (how == "menu")
                ClickValueMenu(window, Field<TextBlock>(window, "DebugFont", 0), "FontItem");
            else
                ClickOn(window, Field<Button>(window, "DebugFont"));
            return await Opened<FontDialog>(window);
        }
        var dialog = await Open();
        Assert.Equal("No such font", Find<ListBox>(dialog, "FamilyList").SelectedItem);
        ClickOn(dialog, "ItalicBox");
        ClickOn(dialog, "CancelButton");
        await Until(() => window.OwnedWindows.Count == 0, "the font window closes");
        Assert.False(Row(window, "DebugFont").IsChanged);

        dialog = await Open();
        ClickOn(dialog, "ItalicBox");
        ClickOn(dialog, "OkButton");
        await Until(() => window.OwnedWindows.Count == 0, "the font window closes");
        Assert.Equal($"No such font;{12.5};Bold, Italic", Field<TextBox>(window, "DebugFont").Text);
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        AssertOnlyChanged(before, settings, ("DebugFont", "No such fontPoint12.5Bold Italic"));
    }

    [AvaloniaFact]
    public async Task The_list_can_be_used_with_the_keyboard_alone()
    {
        var before = Unusual();
        var settings = before.ShallowCopy();
        var (window, answer) = await OpenProperties(settings);
        string? Current() => (Find<DataGrid>(window, "PropertyGrid").SelectedItem as PropertyRow)?.Name;
        Assert.True(Find<TextBox>(window, "FilterBox").IsFocused);
        window.KeyTextInput("retry");
        Press(window, PhysicalKey.Enter);
        Assert.Equal("LoggerRetryCount", Current());
        window.KeyTextInput("8");       // The old value is selected, so typing replaces it.
        Press(window, PhysicalKey.Enter);
        Assert.Equal("LoggerRetryAfterSeconds", Current());
        window.KeyTextInput("9");
        Press(window, PhysicalKey.ArrowUp);
        Assert.Equal("LoggerRetryCount", Current());
        Assert.True(Field<TextBox>(window, "LoggerRetryCount").IsFocused);
        Press(window, PhysicalKey.PageDown);
        Assert.Equal("RetryWriteDelay", Current());
        window.KeyTextInput("77");
        Assert.True(window.IsVisible);

        // Over a list of names the arrows go on to the next row instead of changing the value.
        ClickOn(window, "FilterBox");
        Shortcut(window, PhysicalKey.A);
        window.KeyTextInput("TimeoutLogging");
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("TimeoutLoggingActive", Current());
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("TimeoutLoggingActiveObdlink", Current());
        Press(window, PhysicalKey.F4);
        Press(window, PhysicalKey.ArrowDown);
        Press(window, PhysicalKey.Enter);
        Assert.Equal("TimeoutLoggingActiveObdlink", Current());

        // Tab leaves the list, and Enter on the button is OK.
        Press(window, PhysicalKey.Tab);
        Assert.True(Find<Button>(window, "CancelButton").IsFocused);
        Press(window, PhysicalKey.Tab);
        Press(window, PhysicalKey.Enter);
        Assert.True(await Result(answer));
        AssertOnlyChanged(before, settings, ("LoggerRetryCount", "8"), ("LoggerRetryAfterSeconds", "9"), ("RetryWriteDelay", "77"), ("TimeoutLoggingActiveObdlink", "ReadProperty"));

        // From an editor that was clicked, the arrows go on from there.
        (window, answer) = await OpenProperties(settings);
        ClickOn(window, Field<CheckBox>(window, "LoggerJ2534ProcessVisible"));
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("LoggerStartJ2534ProcessDebug", Current());
        ClickOn(window, Field<TextBox>(window, "LoggerFilterRxStatusCustom"));
        Press(window, PhysicalKey.ArrowDown);
        Assert.Equal("LoggerLastFilterOS", Current());
        Type(window, "SuppressAfter", "99");
        Press(window, PhysicalKey.Escape);
        Assert.False(await Result(answer));
        Assert.Equal(10u, settings.SuppressAfter);
    }

    [AvaloniaFact]
    [Trait("Parity", "action:frmPropertyEditor.dataGridView1.DataError")]
    public async Task A_default_value_without_a_name_is_shown_after_the_reset()
    {
        var other = new Other { Shortcut = Keys.F12 };
        var (window, answer) = await OpenProperties(other, canReset: true);
        Assert.Equal("F12", Field<ComboBox>(window, "Shortcut").SelectedItem);
        ClickValueMenu(window, Field<TextBlock>(window, "Shortcut", 0), "ResetItem");
        Assert.Equal((Keys.Control | Keys.F4).ToString(), Field<ComboBox>(window, "Shortcut").SelectedItem);
        ClickOn(window, "OkButton");
        Assert.True(await Result(answer));
        Assert.Equal(Keys.Control | Keys.F4, other.Shortcut);
    }

    // ---------------------------------------------------------------- fonts

    private async Task<(FontDialog Window, Task<SerializableFont?> Answer)> OpenFont(SerializableFont font)
    {
        var answer = FontDialog.AskAsync(owner, font);
        return (await Opened<FontDialog>(owner), answer);
    }

    private static SerializableFont FontOf(string family, float size, FontStyles style = 0, GraphicsUnit unit = GraphicsUnit.Point) => new(new System.Drawing.Font(family, size, style, unit));

    [AvaloniaFact]
    public async Task Font_is_found_by_name_and_previewed()
    {
        string wanted = FontManager.Current.SystemFonts.Select(f => f.Name).Where(n => !n.StartsWith('.')).OrderByDescending(n => n.Length).First();
        var (window, answer) = await OpenFont(FontOf("Not installed here", 8));
        var list = Find<ListBox>(window, "FamilyList");
        // A font that this computer lacks is kept, and named.
        Assert.Equal("Not installed here", list.SelectedItem);
        Assert.Equal($"Not installed here, 8 pt", Text(window, "ChosenText"));
        Assert.Equal(list.Items.Cast<string>().Order(StringComparer.CurrentCultureIgnoreCase), list.Items.Cast<string>());
        Screenshot(window, "font-light");

        Assert.True(Find<TextBox>(window, "SearchBox").IsFocused);
        window.KeyTextInput(wanted.ToUpperInvariant());
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(wanted, list.SelectedItem);
        Assert.All(list.Items.Cast<string>(), n => Assert.Contains(wanted, n, StringComparison.CurrentCultureIgnoreCase));
        window.KeyTextInput("???");
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(list.Items);
        Assert.True(Find<TextBlock>(window, "NothingText").IsVisible);
        Assert.StartsWith(wanted, Text(window, "ChosenText"));

        var size = Find<NumericUpDown>(window, "SizeBox");
        Enter(window, size, "");
        Assert.False(Find<Button>(window, "OkButton").IsEffectivelyEnabled);
        Enter(window, size, "18");
        foreach (string box in new[] { "BoldBox", "ItalicBox", "UnderlineBox", "StrikeoutBox" })
            ClickOn(window, box);
        var preview = Find<TextBlock>(window, "PreviewText");
        Assert.Equal((24.0, FontWeight.Bold, FontStyle.Italic), (preview.FontSize, preview.FontWeight, preview.FontStyle));
        Assert.StartsWith(wanted, preview.FontFamily.ToString());
        Assert.Equal([TextDecorationLocation.Underline, TextDecorationLocation.Strikethrough], preview.TextDecorations!.Select(d => d.Location));
        window.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "font-dark");
        ClickOn(window, "OkButton");
        var font = await Result(answer);
        Assert.Equal((wanted, 18f, GraphicsUnit.Point, FontStyles.Bold | FontStyles.Italic | FontStyles.Underline | FontStyles.Strikeout), (font!.FontFamily, font.Size, font.GraphicsUnit, font.Style));
    }

    [AvaloniaFact]
    public async Task Font_window_returns_what_it_was_given_or_nothing()
    {
        var (window, answer) = await OpenFont(FontOf("Consolas", 8.25f, FontStyles.Underline));
        Assert.True(Find<CheckBox>(window, "UnderlineBox").IsChecked);
        Assert.False(Find<CheckBox>(window, "BoldBox").IsChecked);
        Press(window, PhysicalKey.Enter);
        var font = await Result(answer);
        Assert.Equal(("Consolas", 8.25f, FontStyles.Underline), (font!.FontFamily, font.Size, font.Style));

        // Twelve pixels are nine points.
        (window, answer) = await OpenFont(FontOf("Arial", 12, FontStyles.Bold, GraphicsUnit.Pixel));
        Assert.Equal(9, Find<NumericUpDown>(window, "SizeBox").Value);
        ClickOn(window, "BoldBox");
        ClickOn(window, "OkButton");
        Assert.Equal("Arial;9;Regular", (await Result(answer))!.ToString());

        // A dot does not separate thousands here: 8.5 must not become 85.
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        (window, answer) = await OpenFont(FontOf("Arial", 12));
        Find<NumericUpDown>(window, "SizeBox").NumberFormat = NumberFormatInfo.CurrentInfo;     // Otherwise that of the start of the program.
        Enter(window, Find<NumericUpDown>(window, "SizeBox"), "8,5");
        Assert.Equal("Arial, 8,5 pt", Text(window, "ChosenText"));
        Enter(window, Find<NumericUpDown>(window, "SizeBox"), "9.5");
        Assert.Equal("Arial, 8,5 pt", Text(window, "ChosenText"));
        ClickOn(window, "BoldBox");
        Press(window, PhysicalKey.Escape);
        Assert.Null(await Result(answer));
    }

    [AvaloniaTheory]
    [InlineData(GraphicsUnit.Point, 12, 16)]
    [InlineData(GraphicsUnit.Pixel, 12, 12)]
    [InlineData(GraphicsUnit.World, 12, 12)]
    [InlineData(GraphicsUnit.Inch, 0.5, 48)]
    [InlineData(GraphicsUnit.Document, 75, 24)]
    [InlineData(GraphicsUnit.Millimeter, 25.4, 96)]
    public void Font_size_follows_its_unit(GraphicsUnit unit, double size, double pixels)
    {
        var control = new ContentControl();
        FontDialog.Apply(FontOf("Arial", (float)size, FontStyles.Bold, unit), control);
        Assert.Equal(pixels, control.FontSize, 0.001);
        Assert.Equal((FontWeight.Bold, FontStyle.Normal, "Arial"), (control.FontWeight, control.FontStyle, control.FontFamily.ToString()));
        // Style and weight of an earlier font do not stay.
        FontDialog.Apply(FontOf("Arial", 1, FontStyles.Italic), control);
        Assert.Equal((FontWeight.Normal, FontStyle.Italic), (control.FontWeight, control.FontStyle));
    }

    [AvaloniaTheory]
    [InlineData("Consolas")]
    [InlineData("Courier New")]
    [InlineData("Lucida Console")]
    [InlineData("Menlo")]
    [InlineData("Missing Mono Font")]
    public void Font_with_equal_widths_is_replaced_by_another_one(string family)
    {
        var control = new ContentControl();
        FontDialog.Apply(FontOf(family, 8), control);
        string[] names = [.. control.FontFamily.FamilyNames];
        Assert.Equal(family, names[0]);
        foreach (string known in new[] { "Consolas", "Menlo", "DejaVu Sans Mono" })     // One for each system.
            Assert.Contains(known, names);
        if (!FontManager.Current.SystemFonts.Any(f => names.Contains(f.Name)))
            return;
        double Width(string text) => new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(control.FontFamily), 20, null).Width;
        Assert.Equal(Width("WWWWWW"), Width("iiiiii"), 0.01);
    }

    [AvaloniaFact]
    public void Font_without_name_or_size_still_works()
    {
        // The settings file can have these, for example after a text such as "Consolas" was entered in the original.
        var control = new ContentControl();
        FontDialog.Apply(new SerializableFont("Consolas"), control);
        Assert.Equal(("Consolas", 8 * 96 / 72.0), (control.FontFamily.FamilyNames[0], control.FontSize));
        FontDialog.Apply(new SerializableFont("Arial;x;Bold"), control);
        Assert.Equal(("Arial", 8 * 96 / 72.0, FontWeight.Bold), (control.FontFamily.FamilyNames[0], control.FontSize, control.FontWeight));
        Assert.Null(FontDialog.Decorations(new SerializableFont("Arial;8;Bold")));
    }

    // ---------------------------------------------------------------- colours

    [AvaloniaTheory]
    [InlineData("White", "White")]
    [InlineData("white", "White")]
    [InlineData("#FFFFFF", "White")]
    [InlineData("#47CE47", "#47CE47")]
    [InlineData("#056017", "#056017")]
    [InlineData("#0000ff", "Blue")]
    [InlineData("LightGrey", "LightGrey")]
    [InlineData("1, 2, 3", "#010203")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("no colour", null)]
    [InlineData("#12", "#000012")]
    [InlineData("#GGGGGG", null)]
    [InlineData("1, 2, 300", null)]
    public void Colour_texts_are_read_and_written_as_in_the_original(string? text, string? written)
    {
        Color? color = ColorDialog.FromHtml(text);
        Assert.Equal(written, color == null ? null : ColorDialog.ToHtml(color.Value));
    }

    [AvaloniaFact]
    public async Task Colour_is_typed_chosen_or_cancelled()
    {
        var answer = ColorDialog.AskAsync(owner, Color.FromArgb(0, 71, 206, 71));
        var window = await Opened<ColorDialog>(owner);
        Screenshot(window, "colour-light");
        Assert.Equal(Color.FromRgb(71, 206, 71), Find<ColorView>(window, "ColorView").Color);
        Press(window, PhysicalKey.Enter);
        Assert.Equal(Color.FromRgb(71, 206, 71), await Result(answer));

        answer = ColorDialog.AskAsync(owner, Colors.White);
        window = await Opened<ColorDialog>(owner);
        TypeColor(window, "#12AB34");
        window.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "colour-dark");
        Press(window, PhysicalKey.Enter);
        Assert.Equal(Color.FromRgb(0x12, 0xAB, 0x34), await Result(answer));

        // With the mouse in the field of colours.
        answer = ColorDialog.AskAsync(owner, Colors.White);
        window = await Opened<ColorDialog>(owner);
        var field = window.GetVisualDescendants().OfType<ColorSpectrum>().First();
        await Until(() =>       // It answers when it has drawn itself, which it does on the side.
        {
            Click(window, field);
            return Find<ColorView>(window, "ColorView").Color != Colors.White;
        }, "a click chooses a colour");
        ClickOn(window, "OkButton");
        var chosen = await Result(answer);
        Assert.NotNull(chosen);
        Assert.NotEqual(Colors.White, chosen.Value);

        answer = ColorDialog.AskAsync(owner, Colors.White);
        window = await Opened<ColorDialog>(owner);
        TypeColor(window, "#12AB34");
        Press(window, PhysicalKey.Escape);
        Assert.Null(await Result(answer));
    }
}
