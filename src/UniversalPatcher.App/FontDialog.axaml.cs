using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using FontStyles = System.Drawing.FontStyle;
using GraphicsUnit = System.Drawing.GraphicsUnit;

namespace UniversalPatcher.App;

/// <summary>Asks for a font: family, size and style.</summary>
public sealed partial class FontDialog : Window
{
    private readonly List<string> families;
    /// <summary>What is chosen. The list shows it as selected, unless a search has hidden it.</summary>
    private string family;

    public FontDialog() : this(new SerializableFont(new System.Drawing.Font("Consolas", 8))) { }

    private FontDialog(SerializableFont current)
    {
        current = Complete(current);
        InitializeComponent();
        // Names with a dot in front belong to macOS itself and are not for documents.
        families = FontManager.Current.SystemFonts.Select(f => f.Name).Where(n => !n.StartsWith('.')).ToList();
        family = families.Find(n => n.Equals(current.FontFamily, StringComparison.OrdinalIgnoreCase)) ?? current.FontFamily;
        // A font from another computer can be kept too.
        families = families.Append(family).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        SizeBox.Value = Math.Round((decimal)(PixelSize(current) * 72 / 96), 2);
        BoldBox.IsChecked = current.Style.HasFlag(FontStyles.Bold);
        ItalicBox.IsChecked = current.Style.HasFlag(FontStyles.Italic);
        UnderlineBox.IsChecked = current.Style.HasFlag(FontStyles.Underline);
        StrikeoutBox.IsChecked = current.Style.HasFlag(FontStyles.Strikeout);

        SearchBox.TextChanged += (_, _) => Search();
        FamilyList.SelectionChanged += (_, _) =>
        {
            family = FamilyList.SelectedItem as string ?? family;
            ShowPreview();
        };
        SizeBox.ValueChanged += (_, _) => ShowPreview();
        foreach (var box in new[] { BoldBox, ItalicBox, UnderlineBox, StrikeoutBox })
            box.IsCheckedChanged += (_, _) => ShowPreview();
        Search();
        ShowPreview();
        Opened += (_, _) =>
        {
            FamilyList.ScrollIntoView(family);
            SearchBox.Focus();
        };
    }

    /// <returns>The chosen font, with its size in points, or null when cancelled.</returns>
    public static Task<SerializableFont?> AskAsync(Window owner, SerializableFont current) => new FontDialog(current).ShowDialog<SerializableFont?>(owner);

    private void Search()
    {
        var found = families.Where(n => n.Contains(SearchBox.Text?.Trim() ?? "", StringComparison.CurrentCultureIgnoreCase)).ToList();
        string wanted = found.Contains(family) ? family : found.FirstOrDefault() ?? family;
        FamilyList.ItemsSource = found;
        FamilyList.SelectedItem = found.Contains(wanted) ? wanted : null;
        FamilyList.ScrollIntoView(wanted);
        NothingText.IsVisible = found.Count == 0;
    }

    private SerializableFont? Chosen()
    {
        if (SizeBox.Value is not { } size)
            return null;
        FontStyles style = (BoldBox.IsChecked == true ? FontStyles.Bold : 0) | (ItalicBox.IsChecked == true ? FontStyles.Italic : 0)
            | (UnderlineBox.IsChecked == true ? FontStyles.Underline : 0) | (StrikeoutBox.IsChecked == true ? FontStyles.Strikeout : 0);
        return new SerializableFont(new System.Drawing.Font(family, (float)size, style, GraphicsUnit.Point));
    }

    private void ShowPreview()
    {
        SerializableFont? font = Chosen();
        OkButton.IsEnabled = font != null;
        ChosenText.Text = font == null ? "The size is missing." : $"{font.FontFamily}, {font.Size:0.##} pt";
        if (font == null)
            return;
        Apply(font, Preview);
        PreviewText.TextDecorations = Decorations(font);
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(Chosen());
    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    // ---------------------------------------------------------------- using a font from the settings

    /// <summary>Gives a control the font. Lines under and through the text are up to the control, see <see cref="Decorations"/>.</summary>
    public static void Apply(SerializableFont font, TemplatedControl control)
    {
        font = Complete(font);
        control.FontFamily = Family(font.FontFamily);
        control.FontSize = PixelSize(font);
        control.FontWeight = font.Style.HasFlag(FontStyles.Bold) ? FontWeight.Bold : FontWeight.Normal;
        control.FontStyle = font.Style.HasFlag(FontStyles.Italic) ? FontStyle.Italic : FontStyle.Normal;
    }

    /// <returns>The lines under and through the text, or null when the font has none.</returns>
    public static TextDecorationCollection? Decorations(SerializableFont font)
    {
        var lines = new TextDecorationCollection();
        if (font.Style.HasFlag(FontStyles.Underline))
            lines.AddRange(TextDecorations.Underline);
        if (font.Style.HasFlag(FontStyles.Strikeout))
            lines.AddRange(TextDecorations.Strikethrough);
        return lines.Count > 0 ? lines : null;
    }

    /// <summary>A settings file changed by hand can have a font without a name or size. The original uses Consolas 8 then.</summary>
    private static SerializableFont Complete(SerializableFont font) =>
        string.IsNullOrEmpty(font.FontFamily) ? new SerializableFont(new System.Drawing.Font("Consolas", 8))
        : font.Size > 0 ? font : new SerializableFont(new System.Drawing.Font(font.FontFamily, 8, font.Style, GraphicsUnit.Point));

    private static FontFamily Family(string name)
    {
        // Columns only line up in a font with equal widths, and most of these exist on one system only.
        string[] equalWidth = ["mono", "consol", "courier", "code", "menlo", "fixed", "terminal"];
        return new FontFamily(equalWidth.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))
            ? name + ", Consolas, Cascadia Mono, Menlo, DejaVu Sans Mono, Liberation Mono, monospace" : name);
    }

    /// <summary>The size in the units of Avalonia, 96 to the inch.</summary>
    private static double PixelSize(SerializableFont font) => font.Size * font.GraphicsUnit switch
    {
        GraphicsUnit.Point => 96.0 / 72,
        GraphicsUnit.Inch => 96,
        GraphicsUnit.Document => 96.0 / 300,
        GraphicsUnit.Millimeter => 96 / 25.4,
        _ => 1
    };
}
