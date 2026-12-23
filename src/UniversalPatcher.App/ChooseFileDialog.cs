using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace UniversalPatcher.App;

/// <summary>Asks for one file of a list, or another one from disk.</summary>
public sealed class ChooseFileDialog : Window
{
    private sealed record Line(string Path)
    {
        public override string ToString() => System.IO.Path.GetFileName(Path) + "   (" + System.IO.Path.GetDirectoryName(Path) + ")";
    }

    private readonly ObservableCollection<Line> lines = [];
    private readonly ListBox list = new() { Name = "FileList" };
    private readonly TextBlock problem = new() { Name = "ProblemText", IsVisible = false, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    /// <summary>The system's file windows. Replaced in tests, which have none.</summary>
    internal IStorageProvider Storage { get; set; }

    private ChooseFileDialog(string title, string question, IReadOnlyList<string> files, string? selected)
    {
        Title = title;
        (Width, Height, MinWidth, MinHeight) = (620, 380, 380, 260);
        (WindowStartupLocation, ShowInTaskbar) = (WindowStartupLocation.CenterOwner, false);
        Storage = StorageProvider;
        problem[!TextBlock.ForegroundProperty] = this.GetResourceObservable("FailBrush").ToBinding();

        list.ItemsSource = lines;
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        foreach (string file in files)
            LineOf(file);
        list.SelectedItem = lines.FirstOrDefault(l => string.Equals(l.Path, selected, StringComparison.OrdinalIgnoreCase)) ?? lines.FirstOrDefault();
        list.ItemTemplate = new FuncDataTemplate<Line>((line, _) =>
        {
            var text = new TextBlock { Text = line?.ToString() };
            ToolTip.SetTip(text, line?.Path);
            return text;
        });
        list.DoubleTapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null)
                Accept();
        };

        list.AcceptOnEnter(Accept);

        var buttons = new OkCancel(Accept, () => Close(null));
        void Refresh() => buttons.Ok.IsEnabled = list.SelectedItem != null;
        list.SelectionChanged += (_, _) => Refresh();
        Refresh();
        var browse = new Button { Name = "BrowseButton", Content = "Browse…", Margin = new Thickness(0, 12, 0, 0) };
        browse.Click += (_, _) => Browse();
        DockPanel.SetDock(browse, Dock.Left);
        var bottom = new DockPanel { Children = { browse, buttons } };
        var text = new TextBlock { Name = "QuestionText", Text = question, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(text, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(problem, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(20), Children = { text, bottom, problem, list } };
        Opened += (_, _) => list.FocusSelected();
    }

    /// <returns>The full path of the chosen file, or null when cancelled.</returns>
    public static Task<string?> AskAsync(Window owner, string title, string question, IReadOnlyList<string> files, string? selected) =>
        new ChooseFileDialog(title, question, files, selected).ShowDialog<string?>(owner);

    /// <summary>The line of a file, which is added when it is not there yet.</summary>
    private Line LineOf(string file)
    {
        if (lines.FirstOrDefault(l => string.Equals(l.Path, file, StringComparison.OrdinalIgnoreCase)) is { } known)
            return known;
        lines.Add(new Line(file));
        return lines[^1];
    }

    private async void Browse()
    {
        problem.IsVisible = false;
        try
        {
            var picked = await FilePicker.PickAsync(Storage, new FilePickRequest
            {
                Title = Title, Filter = "XML files (*.xml)|*.xml|All files (*.*)|*.*",
                InitialFolder = Path.GetDirectoryName((list.SelectedItem as Line ?? lines.FirstOrDefault())?.Path) ?? ""
            });
            if (picked.Count == 0)
                return;
            list.SelectedItem = LineOf(picked[0]);
            list.FocusSelected();
        }
        catch (IOException ex)
        {
            (problem.Text, problem.IsVisible) = (ex.Message, true);
        }
    }

    private void Accept()
    {
        if (list.SelectedItem is Line line)
            Close(line.Path);
    }
}
