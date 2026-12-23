using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace UniversalPatcher.App;

/// <summary>The settings people change most, as the original's frmMoreSettings. The fields are bound to a copy of the settings.</summary>
public sealed partial class MoreSettingsWindow : Window
{
    private static readonly string ProgramFilter = OperatingSystem.IsWindows() ? "EXE (*.exe)|*.exe|All (*.*)|*.*" : "All (*.*)|*.*";

    private readonly UpatcherSettings settings;
    /// <summary>The setting behind each colour button.</summary>
    private readonly Dictionary<Button, (Func<string> Read, Action<string> Write)> colors = [];
    internal IStorageProvider Storage { get; set; }

    public MoreSettingsWindow() : this(new UpatcherSettings()) { }

    private MoreSettingsWindow(UpatcherSettings settings)
    {
        this.settings = settings;
        InitializeComponent();
        Storage = StorageProvider;

        // "All settings" takes any number. Such a value is shown as it is, and stays unless the user changes it.
        foreach (var (box, value) in new[] { (KeypressWaitBox, settings.keyPressWait100ms), (TableNamesBox, settings.TunerMinTableEquivalency),
            (TablePropertiesBox, settings.TableEditorMinOtherEquivalency), (SplashTimeBox, settings.SplashShowTime) })
        {
            box.Minimum = Math.Min(0, value);
            box.Maximum = Math.Max(box == SplashTimeBox ? 10000 : 100, value);
        }
        // Numbers only take digits, as in the original. Other text would silently give way to the old number.
        AddHandler(TextInputEvent, (_, e) => e.Handled = e.Source is TextBox { TemplatedParent: NumericUpDown } && e.Text?.All(c => char.IsAsciiDigit(c) || c == '-') == false, RoutingStrategies.Tunnel);
        DataContext = settings;
        UnitSystemBox.ItemsSource = new[] { "Native (as defined)", "Metric", "Imperial" };     // In the order of UnitSystemSelection.
        UnitSystemBox.SelectedIndex = (int)settings.TunerUnitSystem;
        UnitSystemBox.SelectionChanged += (_, _) => settings.TunerUnitSystem = (UnitSystemSelection)UnitSystemBox.SelectedIndex;
        ConnectColor(ColorMinButton, () => settings.TunerColorsMin, text => settings.TunerColorsMin = text);
        ConnectColor(ColorMid1Button, () => settings.TunerColorsMid1, text => settings.TunerColorsMid1 = text);
        ConnectColor(ColorMid2Button, () => settings.TunerColorsMid2, text => settings.TunerColorsMid2 = text);
        ConnectColor(ColorMaxButton, () => settings.TunerColorsMax, text => settings.TunerColorsMax = text);
    }

    /// <returns>A changed copy of the settings, or null when cancelled. The caller stores it.</returns>
    public static async Task<UpatcherSettings?> AskAsync(Window owner, UpatcherSettings current)
    {
        var window = new MoreSettingsWindow(current.ShallowCopy());
        return await window.ShowDialog<bool>(owner) ? window.settings : null;
    }

    private void ConnectColor(Button button, Func<string> read, Action<string> write)
    {
        colors.Add(button, (read, write));
        ShowColor(button, read());
    }

    private static void ShowColor(Button button, string text)
    {
        button.GetLogicalDescendants().OfType<Border>().Single().Background = ColorDialog.FromHtml(text) is { } color ? new SolidColorBrush(color) : null;
        ToolTip.SetTip(button, text);
    }

    private async void OnColorClick(object? sender, RoutedEventArgs e)
    {
        var button = (Button)sender!;
        var (read, write) = colors[button];
        Color? before = ColorDialog.FromHtml(read());
        if (await ColorDialog.AskAsync(this, before ?? Colors.White) is not { } picked || picked == before)
            return;
        write(ColorDialog.ToHtml(picked));
        ShowColor(button, read());
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var picked = await FilePicker.PickAsync(Storage, new FilePickRequest { Mode = FilePickMode.Open, Title = "Select flash application", Filter = ProgramFilter, InitialFolder = Helpers.GetLastFolder(ProgramFilter) });
            if (picked.Count == 0)
                return;
            FlashAppBox.Text = picked[0];
            Helpers.SetLastFolder(ProgramFilter, Path.GetDirectoryName(picked[0]));
        }
        catch (IOException ex)
        {
            MessageText.Text = ex.Message;
        }
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        // An emptied field leaves the setting as it was, which is not what the user sees.
        if (this.GetLogicalDescendants().OfType<NumericUpDown>().FirstOrDefault(n => n.Value == null) is { } empty)
        {
            MessageText.Text = "A number is missing.";
            empty.GetVisualDescendants().OfType<TextBox>().First().Focus();
            return;
        }
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
