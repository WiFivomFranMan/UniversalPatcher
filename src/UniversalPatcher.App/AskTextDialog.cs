using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace UniversalPatcher.App;

/// <summary>Asks for one line of text, such as a name.</summary>
public sealed class AskTextDialog : Window
{
    private AskTextDialog(string title, string question, string text)
    {
        Title = title;
        (Width, SizeToContent, CanResize) = (440, SizeToContent.Height, false);
        (WindowStartupLocation, ShowInTaskbar) = (WindowStartupLocation.CenterOwner, false);
        var answer = new TextBox { Name = "AnswerBox", Text = text, ClearSelectionOnLostFocus = false };
        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 8,
            Children = { new TextBlock { Name = "QuestionText", Text = question, TextWrapping = TextWrapping.Wrap }, answer, new OkCancel(() => Close(answer.Text ?? ""), () => Close(null)) }
        };
        Opened += (_, _) =>
        {
            answer.Focus();
            answer.SelectAll();
        };
    }

    /// <returns>The text, which can be empty, or null when cancelled.</returns>
    public static Task<string?> AskAsync(Window owner, string title, string question, string text = "") =>
        new AskTextDialog(title, question, text).ShowDialog<string?>(owner);
}
