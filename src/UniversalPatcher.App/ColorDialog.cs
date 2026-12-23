using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using ColorTranslator = System.Drawing.ColorTranslator;

namespace UniversalPatcher.App;

/// <summary>Asks for a colour, and translates between colours and the texts the settings file has for them.</summary>
public sealed class ColorDialog : Window
{
    private readonly ColorView view = new() { Name = "ColorView", IsAlphaEnabled = false, IsAlphaVisible = false };

    private ColorDialog(Color current)
    {
        Title = "Select colour";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Styles.Add(new StyleInclude((Uri?)null) { Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml") });
        view.Color = current;

        var ok = new Button { Name = "OkButton", Content = "OK", IsDefault = true, Classes = { "accent" } };
        ok.Click += (_, _) => Close(view.Color);
        var cancel = new Button { Name = "CancelButton", Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } };
        Content = new StackPanel { Margin = new Thickness(16), Spacing = 16, Children = { view, buttons } };
    }

    /// <returns>The chosen colour, or null when cancelled.</returns>
    public static async Task<Color?> AskAsync(Window owner, Color current) => await new ColorDialog(current).ShowDialog<Color?>(owner);

    /// <summary>A colour as the original stores it: by its name when it has one, such as White, otherwise as #RRGGBB.</summary>
    public static string ToHtml(Color color) => ColorTranslator.ToHtml(ColorTranslator.FromWin32(color.R | color.G << 8 | color.B << 16));

    /// <returns>Null when the text is not a colour.</returns>
    public static Color? FromHtml(string? text)
    {
        try
        {
            var color = ColorTranslator.FromHtml(text ?? "");
            return color.IsEmpty ? null : Color.FromRgb(color.R, color.G, color.B);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return null;
        }
    }
}
