using System.Windows.Forms;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Button = Avalonia.Controls.Button;

namespace UniversalPatcher.App;

/// <summary>A question from the engine with one button per answer.</summary>
public sealed class ChoiceDialog : Window
{
    private ChoiceDialog(string title, string text, IEnumerable<(string Label, object Value)> choices, Orientation direction)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 640;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var buttons = new StackPanel { Orientation = direction, Spacing = 8, HorizontalAlignment = direction == Orientation.Horizontal ? HorizontalAlignment.Right : HorizontalAlignment.Stretch };
        foreach (var (label, value) in choices)
        {
            var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, IsDefault = buttons.Children.Count == 0 };
            button.Click += (_, _) => Close(value);
            buttons.Children.Add(button);
        }
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 16,
            Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, buttons }
        };
    }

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
        var dialog = new ChoiceDialog(question.Title is { Length: > 0 } title ? title : "Universal Patcher", question.Text, choices, Orientation.Horizontal);
        // Closing the window without choosing means the same as in Windows Forms.
        object? answer = await dialog.ShowDialog<object?>(owner);
        return answer is DialogResult result ? result : question.Buttons switch
        {
            MessageBoxButtons.OK => DialogResult.OK,
            MessageBoxButtons.YesNo => DialogResult.No,
            MessageBoxButtons.AbortRetryIgnore => DialogResult.Abort,
            _ => DialogResult.Cancel
        };
    }

    /// <summary>Which controller of a multi-controller .phz to open; -1 when cancelled, as the engine expects.</summary>
    public static async Task<int> PickControllerAsync(Window owner, PhzFile phz)
    {
        var choices = phz.MainControllers.Select(c => (
            string.Join("   ", new[] { "ID " + c.Id, c.Type, c.ModuleType, "OS " + c.Osid, $"{c.Size:N0} bytes" }.Where(s => !string.IsNullOrWhiteSpace(s))), (object)c.Id));
        var dialog = new ChoiceDialog("Select controller", Path.GetFileName(phz.FileName) + " holds more than one controller. Which one do you want to open?", choices, Orientation.Vertical);
        return await dialog.ShowDialog<object?>(owner) is int id ? id : -1;
    }
}
