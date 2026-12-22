using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace UniversalPatcher.App;

/// <summary>Asks which controller of a .phz file to open, as the original's frmSelectPhzController.</summary>
public sealed class ControllerDialog : Window
{
    private sealed record Row(int Id, string Type, string Module, string Osid, long Size);

    private readonly DataGrid list = new() { Name = "ControllerGrid", IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal };

    private ControllerDialog(PhzFile phz)
    {
        string file = Path.GetFileName(phz.FileName);
        Title = "Select controller - " + file;
        (Width, Height, MinWidth, MinHeight) = (600, 320, 420, 240);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        void Column(string header, string property, int width, string? format = null) =>
            list.Columns.Add(new DataGridTextColumn { Header = header, Binding = new ReflectionBinding(property) { StringFormat = format }, Width = new DataGridLength(width) });
        Column("ID", nameof(Row.Id), 60);
        Column("Type", nameof(Row.Type), 100);
        Column("Module", nameof(Row.Module), 110);
        Column("OSID", nameof(Row.Osid), 120);
        Column("Size", nameof(Row.Size), 130, "{0:N0}");
        var rows = phz.MainControllers.Select(c => new Row(c.Id, c.Type ?? "", c.ModuleType ?? "", c.Osid ?? "", c.Size)).ToList();
        list.ItemsSource = rows;
        list.SelectedItem = rows.FirstOrDefault();
        list.DoubleTapped += (_, e) =>
        {
            // Not on a header: that sorts the list.
            if (e.Source is Visual clicked && clicked.FindAncestorOfType<DataGridRow>(includeSelf: true) != null)
                Accept();
        };
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)     // The list would use it to go to the next row.
            {
                e.Handled = true;
                Accept();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        var open = new Button { Name = "OpenButton", Content = "Open", IsDefault = true, Classes = { "accent" } };
        open.Click += (_, _) => Accept();
        var cancel = new Button { Name = "CancelButton", Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close(-1);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { cancel, open } };
        var text = new TextBlock { Text = file + " holds more than one controller. Which one do you want to open?", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(text, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(20), Children = { text, buttons, list } };
        Opened += (_, _) => list.Focus();
    }

    private void Accept()
    {
        if (list.SelectedItem is Row row)
            Close(row.Id);
    }

    /// <returns>The chosen id, or -1 when cancelled, as the engine expects.</returns>
    public static async Task<int> AskAsync(Window owner, PhzFile phz) => await new ControllerDialog(phz).ShowDialog<int?>(owner) ?? -1;
}
