using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace UniversalPatcher.App;

/// <summary>The menu of the right mouse button on a log.</summary>
internal sealed class LogMenu : ContextMenu
{
    private readonly LogView log;
    private readonly MenuItem undo, redo, cut, copy, paste, delete, selectAll;

    protected override Type StyleKeyOverride => typeof(ContextMenu);

    public LogMenu(LogView log, Func<Task> chooseFont, Func<Task> save)
    {
        this.log = log;
        MenuItem Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            Items.Add(item);
            return item;
        }
        undo = Add("_Undo", () => log.Undo());
        redo = Add("_Redo", () => log.Redo());
        Items.Add(new Separator());
        cut = Add("Cu_t", log.Cut);
        copy = Add("_Copy", log.Copy);
        paste = Add("_Paste", log.Paste);
        delete = Add("_Delete", log.Delete);
        Items.Add(new Separator());
        selectAll = Add("Select _all", log.SelectAll);
        Add("_Font…", async () => await chooseFont());
        Add("_Save…", async () => await save());
        Add("S_earch…", log.Search);
        Opening += (_, _) => ShowWhatIsPossible();
        log.ContextMenu = this;
    }

    private async void ShowWhatIsPossible()
    {
        bool selected = log.SelectionLength > 0;
        undo.IsEnabled = log.CanUndo;
        redo.IsEnabled = log.CanRedo;
        cut.IsEnabled = copy.IsEnabled = delete.IsEnabled = selected;
        selectAll.IsEnabled = log.Document.TextLength > 0 && log.SelectionLength < log.Document.TextLength;
        paste.IsEnabled = false;
        if (TopLevel.GetTopLevel(log)?.Clipboard is { } clipboard)
            paste.IsEnabled = !string.IsNullOrEmpty(await clipboard.TryGetTextAsync());
    }
}
