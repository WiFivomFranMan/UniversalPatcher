using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Reactive;
using Avalonia.VisualTree;

namespace UniversalPatcher.App;

/// <summary>All properties of any object, as the original's frmPropertyEditor. The object only changes when OK accepts every value.</summary>
public sealed partial class PropertyWindow : Window
{
    private readonly object target;
    private readonly List<PropertyRow> rows;
    private readonly bool canReset;
    private List<PropertyRow> shown = [];

    public PropertyWindow() : this(new UpatcherSettings(), "Properties", false, "") { }

    private PropertyWindow(object target, string title, bool canReset, string filter)
    {
        (this.target, this.canReset) = (target, canReset);
        rows = PropertyRow.Of(target);
        // Built anew for each row: a list that is given another row's names would lose its value.
        DataTemplates.Add(new FuncDataTemplate<PropertyRow>((row, _) => Editor(row), supportsRecycling: false));
        InitializeComponent();
        Title = title;
        FilterBox.Text = filter;
        // The event TextChanged comes later, when a row may have been selected already.
        FilterBox.GetObservable(TextBox.TextProperty).Subscribe(new AnonymousObserver<string?>(_ => Filter()));
        foreach (PropertyRow row in rows)
            row.PropertyChanged += (_, _) => MessageText.ClearValue(TextBlock.TextProperty);     // It was about the value before.
        PropertyGrid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
        // A click into an editor does not reach the list, which would select the row.
        PropertyGrid.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (e.Source is TextBox or ComboBox or Button)
                SelectRowOf(e.Source);
        });
        PropertyGrid.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(PropertyGrid).Properties.IsRightButtonPressed)
                SelectRowOf(e.Source);
        }, handledEventsToo: true);
        Opened += (_, _) => FilterBox.Focus();
    }

    /// <summary>Lets the user edit an object.</summary>
    /// <param name="canReset">Offer "Reset to default value", which takes the value a new object of the same type has.</param>
    /// <param name="filter">Text the names must contain. The user can change it.</param>
    /// <returns>True when the object was accepted with OK. When false, it is as it was.</returns>
    public static Task<bool> AskAsync(Window owner, object target, string title, bool canReset = false, string filter = "") =>
        new PropertyWindow(target, title, canReset, filter).ShowDialog<bool>(owner);

    private void Filter()
    {
        shown = rows.Where(r => r.Name.Contains(FilterBox.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToList();
        PropertyGrid.ItemsSource = shown;
    }

    // ---------------------------------------------------------------- one editor per type

    private Control Editor(PropertyRow row)
    {
        BindingBase To(string property, BindingMode mode = BindingMode.TwoWay) => new ReflectionBinding(property) { Source = row, Mode = mode };
        switch (row.Kind)
        {
            case PropertyKind.YesNo:
                return new CheckBox { [!CheckBox.IsCheckedProperty] = To(nameof(PropertyRow.IsYes)) };
            case PropertyKind.Choice:
                return new ComboBox { ItemsSource = row.Choices, [!ComboBox.SelectedItemProperty] = To(nameof(PropertyRow.Text)) };
            case PropertyKind.Fixed:
                return new TextBlock { Classes = { "fixed" }, [!TextBlock.TextProperty] = To(nameof(PropertyRow.Text), BindingMode.OneWay), [!ToolTip.TipProperty] = To(nameof(PropertyRow.Text), BindingMode.OneWay) };
        }
        var text = new TextBox { [!TextBox.TextProperty] = To(nameof(PropertyRow.Text)), [!ToolTip.TipProperty] = To(nameof(PropertyRow.Problem), BindingMode.OneWay) };
        text.BindClass("wrong", To(nameof(PropertyRow.IsWrong), BindingMode.OneWay), null!);
        if (row.Kind == PropertyKind.Text)
            return text;
        var choose = new Button { Content = "Choose…", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, [DockPanel.DockProperty] = Dock.Right };
        choose.Click += async (_, _) => await ChooseFontAsync(row);
        return new DockPanel { Children = { choose, text } };
    }

    private async Task ChooseFontAsync(PropertyRow row)
    {
        if (await FontDialog.AskAsync(this, row.Font ?? new SerializableFont(new System.Drawing.Font("Consolas", 8))) is { } font)
            row.Set(font);
    }

    // ---------------------------------------------------------------- moving around with the keyboard

    private async void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        bool listIsOpen = (e.Source as ILogical)?.FindLogicalAncestorOfType<ComboBox>(includeSelf: true)?.IsDropDownOpen == true;
        if (listIsOpen || e.Source is Button and not CheckBox && e.Key == Key.Enter)
            return;
        int step = e.KeyModifiers != KeyModifiers.None ? 0 : e.Key switch { Key.Up => -1, Key.Down or Key.Enter => 1, Key.PageUp => -10, Key.PageDown => 10, _ => 0 };
        if (step != 0)
        {
            e.Handled = true;
            Select(shown.ElementAtOrDefault(Math.Clamp(shown.IndexOf((PropertyRow)PropertyGrid.SelectedItem) + step, 0, Math.Max(0, shown.Count - 1))));
            return;
        }
        // Inside a text these work on its letters, unless several rows are selected.
        if (e.Source is TextBox && PropertyGrid.SelectedItems.Count < 2 || Application.Current?.PlatformSettings?.HotkeyConfiguration is not { } keys)
            return;
        if (keys.Copy.Any(k => k.Matches(e)))
            await DoAsync(CopyAsync);
        else if (keys.Cut.Any(k => k.Matches(e)))
            await DoAsync(CutAsync);
        else if (keys.Paste.Any(k => k.Matches(e)))
            await DoAsync(PasteAsync);

        async Task DoAsync(Func<Task> work)
        {
            e.Handled = true;
            await work();
        }
    }

    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down))
            return;
        e.Handled = true;
        Select(shown.FirstOrDefault());
    }

    /// <summary>Shows a row and puts the cursor into it.</summary>
    private void Select(PropertyRow? row)
    {
        if (row == null)
            return;
        PropertyGrid.SelectedItem = row;
        // The list can only scroll to rows it has laid out, and the editor exists after scrolling.
        PropertyGrid.UpdateLayout();
        PropertyGrid.ScrollIntoView(row, PropertyGrid.Columns[^1]);
        PropertyGrid.UpdateLayout();
        var editor = PropertyGrid.Columns[^1].GetCellContent(row)?.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c is TextBox or CheckBox or ComboBox);
        (editor ?? PropertyGrid).Focus(NavigationMethod.Tab);
        (editor as TextBox)?.SelectAll();
    }

    private void SelectRowOf(object? source)
    {
        if ((source as Control)?.DataContext is PropertyRow row && !PropertyGrid.SelectedItems.Contains(row))
            PropertyGrid.SelectedItem = row;
    }

    // ---------------------------------------------------------------- the menu of the list

    private List<PropertyRow> Selected => shown.Where(PropertyGrid.SelectedItems.Contains).ToList();

    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var selected = Selected;
        CutItem.IsEnabled = CopyItem.IsEnabled = PasteItem.IsEnabled = selected.Count > 0;
        ResetItem.IsEnabled = canReset && selected.Count > 0;
        FontItem.IsEnabled = selected is [{ Kind: PropertyKind.Font }];
    }

    private async void OnCutClick(object? sender, RoutedEventArgs e) => await CutAsync();
    private async void OnCopyClick(object? sender, RoutedEventArgs e) => await CopyAsync();
    private async void OnPasteClick(object? sender, RoutedEventArgs e) => await PasteAsync();

    private async Task CopyAsync()
    {
        if (Selected is { Count: > 0 } selected && Clipboard != null)
            await Clipboard.SetTextAsync(string.Join("\r\n", selected.Select(r => r.Text)));
    }

    private async Task CutAsync()
    {
        await CopyAsync();
        var kept = Selected.Where(r => r.Kind is PropertyKind.YesNo or PropertyKind.Choice or PropertyKind.Fixed).Select(r => r.Name).ToList();
        foreach (PropertyRow row in Selected.Where(r => !kept.Contains(r.Name)))
            row.Text = "";
        if (kept.Count > 0)
            MessageText.Text = "Only copied, because it cannot be empty: " + string.Join(", ", kept);
    }

    /// <summary>Puts each line of the clipboard into one row, from the first selected one down. A tab ends the value.</summary>
    private async Task PasteAsync()
    {
        if (Selected.FirstOrDefault() is not { } first || Clipboard == null || await Clipboard.TryGetTextAsync() is not { Length: > 0 } text)
            return;
        var lines = text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Split('\t')[0]).ToList();
        if (lines.Count > 1 && lines[^1] == "")     // The end of the last line, not one more value.
            lines.RemoveAt(lines.Count - 1);
        var pasted = shown.Skip(shown.IndexOf(first)).Zip(lines).ToList();
        foreach (var (row, line) in pasted)
        {
            string? problem = row.Kind == PropertyKind.Fixed ? row.Name + " cannot be changed here." : row.ProblemWith(line);
            if (problem != null)
            {
                MessageText.Text = "Nothing was pasted. " + problem;
                return;
            }
        }
        foreach (var (row, line) in pasted)
            row.Paste(line);
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        object defaults = Activator.CreateInstance(target.GetType())!;
        foreach (PropertyRow row in Selected)
            row.Reset(defaults);
    }

    private async void OnFontClick(object? sender, RoutedEventArgs e) => await ChooseFontAsync(Selected[0]);

    // ---------------------------------------------------------------- done

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (Accept())
            Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private bool Accept()
    {
        var changed = rows.Where(r => r.IsChanged).ToList();
        if (changed.Find(r => r.Problem != null) is { } wrong)
        {
            Refuse(wrong, wrong.Problem!);
            return false;
        }
        string item = rows.FirstOrDefault()?.Text ?? "";
        for (int i = 0; i < changed.Count; i++)
        {
            try
            {
                changed[i].Write();
            }
            catch (TargetInvocationException ex)
            {
                for (int done = i - 1; done >= 0; done--)
                    changed[done].Undo();
                Refuse(changed[i], $"{changed[i].Name}: {ex.InnerException?.Message}");
                return false;
            }
        }
        foreach (PropertyRow row in changed)
            row.Remember(Title ?? "", item);
        return true;
    }

    private void Refuse(PropertyRow row, string message)
    {
        if (!shown.Contains(row))
            FilterBox.Text = "";
        Select(row);
        MessageText.Text = message;
    }
}
