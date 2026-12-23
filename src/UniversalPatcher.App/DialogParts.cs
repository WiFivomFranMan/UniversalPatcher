using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace UniversalPatcher.App;

/// <summary>The two buttons at the bottom of a question. They also answer to Enter and Escape.</summary>
internal sealed class OkCancel : StackPanel
{
    public Button Ok { get; } = new() { Name = "OkButton", Content = "OK", IsDefault = true, Classes = { "accent" } };

    public OkCancel(Action ok, Action cancel)
    {
        (Orientation, Spacing, HorizontalAlignment, Margin) = (Orientation.Horizontal, 8, HorizontalAlignment.Right, new Thickness(0, 12, 0, 0));
        var no = new Button { Name = "CancelButton", Content = "Cancel", IsCancel = true };
        no.Click += (_, _) => cancel();
        Ok.Click += (_, _) => ok();
        Children.AddRange([no, Ok]);
    }
}

internal static class DialogLists
{
    /// <summary>Shows the selected line and lets the arrow keys start there. A list itself does not take the keyboard, its lines do.</summary>
    public static void FocusSelected(this ListBox list)
    {
        if (list.SelectedIndex < 0)
            return;
        list.ScrollIntoView(list.SelectedIndex);
        list.UpdateLayout();
        list.ContainerFromIndex(list.SelectedIndex)?.Focus();
    }

    /// <summary>Enter answers the question. A list would keep that key for itself.</summary>
    public static void AcceptOnEnter(this ListBox list, Action accept) => list.AddHandler(InputElement.KeyDownEvent, (_, e) =>
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        accept();
    }, RoutingStrategies.Tunnel);
}
