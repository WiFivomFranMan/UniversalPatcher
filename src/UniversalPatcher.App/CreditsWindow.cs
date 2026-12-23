using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace UniversalPatcher.App;

/// <summary>Shows Credits.rtf from the program's folder.</summary>
public sealed class CreditsWindow : Window
{
    private CreditsWindow(IReadOnlyList<RtfParagraph> paragraphs)
    {
        Title = "Credits";
        (Width, Height, MinWidth, MinHeight) = (640, 720, 320, 240);
        (WindowStartupLocation, ShowInTaskbar) = (WindowStartupLocation.CenterOwner, false);

        var text = new StackPanel { Name = "CreditsText", Margin = new Thickness(24, 16) };
        // Text can only be selected within one block, so paragraphs with the same alignment share one.
        // Its background lets the mouse start between the letters too.
        SelectableTextBlock? block = null;
        foreach (RtfParagraph paragraph in paragraphs)
        {
            TextAlignment alignment = AlignmentOf(paragraph);
            if (block != null && block.TextAlignment == alignment)
                block.Inlines!.Add(new Run("\n"));
            else
                text.Children.Add(block = new SelectableTextBlock { TextAlignment = alignment, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent });
            foreach (RtfRun run in paragraph.Runs)
            {
                double size = run.Size * 96 / 72;   // Points to pixels.
                block.Inlines!.Add(new Run(run.Text)
                {
                    FontSize = size, FontWeight = run.Bold ? FontWeight.Bold : FontWeight.Normal, FontStyle = run.Italic ? FontStyle.Italic : FontStyle.Normal
                });
                // Not a number at first, which means the normal height.
                block.LineHeight = double.IsNaN(block.LineHeight) ? size * 1.65 : Math.Max(block.LineHeight, size * 1.65);
            }
        }

        var close = new Button { Name = "CloseButton", Content = "Close", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 12) };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        // Clicking a long text must not scroll to its start.
        Content = new DockPanel { Children = { close, new ScrollViewer { Name = "CreditsScroll", Content = text, BringIntoViewOnFocusChange = false } } };
    }

    private static TextAlignment AlignmentOf(RtfParagraph paragraph) => paragraph.Alignment switch
    {
        RtfAlignment.Center => TextAlignment.Center,
        RtfAlignment.Right => TextAlignment.Right,
        RtfAlignment.Justify => TextAlignment.Justify,
        _ => TextAlignment.Left
    };

    /// <summary>Replaced in tests, which also need one that is missing.</summary>
    internal static string FileName { get; set; } = Path.Combine(AppContext.BaseDirectory, "Credits.rtf");

    /// <exception cref="IOException">The file is missing or damaged. The message can be shown to the user.</exception>
    public static async Task ShowAsync(Window owner)
    {
        string file = FileName;
        List<RtfParagraph> text;
        try
        {
            text = RtfText.Read(File.ReadAllText(file, Encoding.Latin1));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            string reason = ex is FileNotFoundException or DirectoryNotFoundException ? "It is missing in " + Path.GetDirectoryName(file) + "." : ex.Message;
            throw new IOException("The credits cannot be shown, because " + Path.GetFileName(file) + " could not be read. " + reason, ex);
        }
        await new CreditsWindow(text).ShowDialog(owner);
    }
}
