using System.Windows.Forms;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Button = Avalonia.Controls.Button;

namespace UniversalPatcher.App;

/// <summary>A question from the engine with one button per answer.</summary>
public sealed class ChoiceDialog : Window
{
    private ChoiceDialog(string title, string text, MessageBoxIcon icon, IEnumerable<(string Label, object Value)> choices)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 640;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (label, value) in choices)
        {
            var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, IsDefault = buttons.Children.Count == 0 };
            button.Click += (_, _) => Close(value);
            buttons.Children.Add(button);
        }
        var message = new DockPanel { HorizontalSpacing = 16 };
        if (Symbol(icon) is { } symbol)
        {
            message.Children.Add(new TextBlock { Name = "Symbol", Text = symbol, FontSize = 28, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Top });
        }
        message.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        Content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 16, Children = { message, buttons } };
    }

    private static string? Symbol(MessageBoxIcon icon) => icon switch
    {
        MessageBoxIcon.Question => "?",
        MessageBoxIcon.Warning => "!",
        MessageBoxIcon.Error => "\u00D7",
        MessageBoxIcon.Information => "i",
        _ => null
    };

    public static async Task<DialogResult> AskAsync(Window owner, HostQuestion question)
    {
        (string, object)[] choices = question.Buttons switch
        {
            MessageBoxButtons.OK => [("OK", DialogResult.OK)],
            MessageBoxButtons.OKCancel => [("OK", DialogResult.OK), ("Cancel", DialogResult.Cancel)],
            MessageBoxButtons.YesNo => [("Yes", DialogResult.Yes), ("No", DialogResult.No)],
            MessageBoxButtons.YesNoCancel => [("Yes", DialogResult.Yes), ("No", DialogResult.No), ("Cancel", DialogResult.Cancel)],
            MessageBoxButtons.RetryCancel => [("Retry", DialogResult.Retry), ("Cancel", DialogResult.Cancel)],
            MessageBoxButtons.AbortRetryIgnore => [("Abort", DialogResult.Abort), ("Retry", DialogResult.Retry), ("Ignore", DialogResult.Ignore)],
            _ => throw new ArgumentOutOfRangeException(nameof(question), question.Buttons, null)
        };
        var dialog = new ChoiceDialog(question.Title is { Length: > 0 } title ? title : "Universal Patcher", question.Text, question.Icon, choices);
        // Closing the window without choosing gives the most careful answer. Windows Forms cannot close these two
        // kinds without an answer at all: Yes/No and Abort/Retry/Ignore.
        object? answer = await dialog.ShowDialog<object?>(owner);
        return answer is DialogResult result ? result : question.Buttons switch
        {
            MessageBoxButtons.OK => DialogResult.OK,
            MessageBoxButtons.YesNo => DialogResult.No,
            MessageBoxButtons.AbortRetryIgnore => DialogResult.Abort,
            _ => DialogResult.Cancel
        };
    }
}
