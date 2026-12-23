using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Item = UniversalPatcher.ConfigSelectDialog.Item;

namespace UniversalPatcher.App;

/// <summary>Asks which definition files to load: Tuner configs, TableSeek files, or both.</summary>
public sealed class DefinitionsDialog : Window
{
    private readonly TextBlock problem = new() { Name = "ProblemText", IsVisible = false, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    /// <summary>The system's file windows. Replaced in tests, which have none.</summary>
    internal IStorageProvider Storage { get; set; }

    private DefinitionsDialog(DefinitionChoiceRequest request)
    {
        // The original has one window with both lists, where either can be empty, and one with only TableSeek files.
        bool both = request.CanSkipDuplicates || request.TunerFiles.Count > 0;
        Title = request.Title;
        (Width, Height, MinWidth, MinHeight) = both ? (620, 580, 420, 420) : (560, 400, 380, 300);
        (WindowStartupLocation, ShowInTaskbar) = (WindowStartupLocation.CenterOwner, false);
        Storage = StorageProvider;
        problem[!TextBlock.ForegroundProperty] = this.GetResourceObservable("FailBrush").ToBinding();

        var tuner = ConfigSelectDialog.MakeList(request.TunerFiles, request.SelectedTunerFiles);
        var seek = ConfigSelectDialog.MakeList(request.TableSeekFiles, request.SelectedTableSeekFiles);
        var rows = new Grid { Margin = new Thickness(20) };
        void Add(Control control, GridLength height)
        {
            Grid.SetRow(control, rows.RowDefinitions.Count);
            rows.RowDefinitions.Add(new RowDefinition(height));
            rows.Children.Add(control);
        }
        void AddList(string name, ObservableCollection<Item> items, ConfigSelectDialog.Header header)
        {
            ListBox list = ListOf(name + "List", items);
            Add(HeaderOf(name, header, items, list), GridLength.Auto);
            Add(list, GridLength.Star);
        }

        Add(new TextBlock { Name = "PromptText", Text = request.Prompt, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold }, GridLength.Auto);
        if (both)
            AddList("Tuner", tuner, ConfigSelectDialog.MakeHeader("Tuner configs (upx/xml):", TunerPaths.Root, "Select Tuner config files"));
        AddList("Seek", seek, ConfigSelectDialog.MakeHeader("TableSeek files:", XmlPaths.Root, both ? "Select TableSeek files" : request.Title));
        var skip = new CheckBox { Name = "SkipBox", Content = "Skip duplicate tables (same table name already loaded)", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
        if (request.CanSkipDuplicates)
            Add(skip, GridLength.Auto);
        Add(problem, GridLength.Auto);
        static List<string> Ticked(IEnumerable<Item> items) => items.Where(i => i.IsChecked).Select(i => i.Path).ToList();
        void Accept() => Close(new DefinitionChoice
        {
            TunerFiles = Ticked(tuner), TableSeekFiles = Ticked(seek), SkipDuplicates = request.CanSkipDuplicates && skip.IsChecked == true
        });
        Add(new OkCancel(Accept, () => Close(null)), GridLength.Auto);
        foreach (ListBox list in rows.Children.OfType<ListBox>())
            list.AcceptOnEnter(Accept);
        Content = rows;
        Opened += (_, _) =>
        {
            if (rows.Children.OfType<ListBox>().FirstOrDefault(l => l.ItemCount > 0) is not { } first)
                return;
            first.SelectedIndex = 0;
            first.FocusSelected();
        };
    }

    /// <returns>The ticked files, or null when cancelled.</returns>
    public static Task<DefinitionChoice?> AskAsync(Window owner, DefinitionChoiceRequest request) =>
        new DefinitionsDialog(request).ShowDialog<DefinitionChoice?>(owner);

    private DockPanel HeaderOf(string name, ConfigSelectDialog.Header header, ObservableCollection<Item> items, ListBox list)
    {
        Button ButtonOf(string text, string purpose, Action click)
        {
            var button = new Button { Name = name + purpose, Content = text };
            button.Click += (_, _) => click();
            return button;
        }
        void TickAll(bool tick)
        {
            foreach (Item item in items)
                item.IsChecked = tick;
        }
        Button add = ButtonOf("Add…", "Add", () => AddFiles(header.Add, items, list));
        ToolTip.SetTip(add, "Add your own definition file(s) to the list");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, ButtonOf("All", "All", () => TickAll(true)), ButtonOf("None", "None", () => TickAll(false)) } };
        DockPanel.SetDock(buttons, Dock.Right);
        var text = new TextBlock { Text = header.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        return new DockPanel { Margin = new Thickness(0, 12, 0, 4), HorizontalSpacing = 8, Children = { buttons, text } };
    }

    private async void AddFiles(FilePickRequest request, ObservableCollection<Item> items, ListBox list)
    {
        problem.IsVisible = false;
        try
        {
            if (ConfigSelectDialog.AddUserFiles(items, await FilePicker.PickAsync(Storage, request)) is not { } last)
                return;
            list.SelectedItem = last;
            list.FocusSelected();
        }
        catch (IOException ex)
        {
            (problem.Text, problem.IsVisible) = (ex.Message, true);
        }
    }

    /// <summary>A list in which a click anywhere on a line ticks it, and so does the space bar.</summary>
    private static ListBox ListOf(string name, ObservableCollection<Item> items)
    {
        var list = new ListBox { Name = name, ItemsSource = items };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>()) { Setters = { new Setter(PaddingProperty, new Thickness(0)) } });
        list.ItemTemplate = new FuncDataTemplate<Item>((item, _) =>
        {
            // As text of its own: in a plain string "_" would mean a shortcut key, and not be shown.
            var box = new CheckBox { Content = new TextBlock { Text = item?.Text }, Focusable = false, Padding = new Thickness(8, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            box.Bind(CheckBox.IsCheckedProperty, new ReflectionBinding(nameof(Item.IsChecked)) { Mode = BindingMode.TwoWay });
            ToolTip.SetTip(box, item?.Path);
            return box;
        });
        static Item? ItemOf(RoutedEventArgs e) => (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as Item;
        list.AddHandler(PointerPressedEvent, (_, e) =>
        {
            // The box keeps the click for itself, so another line would stay marked.
            if (ItemOf(e) is { } item)
                list.SelectedItem = item;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Space || ItemOf(e) is not { } item)
                return;
            e.Handled = true;
            list.SelectedItem = item;
            item.IsChecked = !item.IsChecked;
        }, RoutingStrategies.Tunnel);
        return list;
    }
}
