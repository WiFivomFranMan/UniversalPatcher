using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Reactive;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace UniversalPatcher.App;

/// <summary>A piece of log text as the engine sends it, not always a whole line.</summary>
public sealed record LogPiece(string Text, bool Bold = false, bool StartsLine = false);

/// <summary>Text with bold parts that grows at the end and can be edited, as in the original. Only draws what is visible, so a long log stays fast.</summary>
public sealed class LogView : TextEditor
{
    private readonly TextSegmentCollection<TextSegment> bold;

    public LogView()
    {
        WordWrap = true;
        ShowLineNumbers = false;
        // Otherwise the end is an empty page below the last line.
        Options.AllowScrollBelowDocument = false;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        bold = new TextSegmentCollection<TextSegment>(Document);
        TextArea.TextView.LineTransformers.Add(new BoldParts(this));
        TextArea.SelectionForeground = Brushes.White;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        // The search bar's own colour is dark, behind dark text.
        this.GetResourceObservable("HitBrush").Subscribe(new AnonymousObserver<object?>(brush => SearchPanel.SetSearchResultsBrush(brush as IBrush)));
    }

    /// <summary>Lines under or through all of the text, if the chosen font has them.</summary>
    public TextDecorationCollection? Decorations
    {
        get;
        set
        {
            field = value;
            TextArea.TextView.Redraw();
        }
    }

    protected override Type StyleKeyOverride => typeof(TextEditor);

    public void Append(IEnumerable<LogPiece> pieces)
    {
        using (Document.RunUpdate())
            foreach (LogPiece piece in pieces)
            {
                if (piece.StartsLine && Document.GetLineByOffset(Document.TextLength).Length > 0)
                    Document.Insert(Document.TextLength, "\n");
                int start = Document.TextLength;
                string text = piece.Text.ReplaceLineEndings("\n");
                Document.Insert(start, text);
                if (piece.Bold && text.Length > 0)
                    bold.Add(new TextSegment { StartOffset = start, Length = text.Length });
            }
        // Undo is for what was typed, not for what the program wrote.
        Document.UndoStack.ClearAll();
        // The end is only known when the new lines have been laid out.
        Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
    }

    /// <summary>The text as it is now, in bold and plain pieces.</summary>
    public IReadOnlyList<LogPiece> Pieces()
    {
        var pieces = new List<LogPiece>();
        int end = 0;
        void Add(int from, int to, bool isBold)
        {
            if (from < to)
                pieces.Add(new LogPiece(Document.GetText(from, to - from), isBold));
        }
        foreach (TextSegment part in bold)
        {
            Add(end, part.StartOffset, false);
            Add(part.StartOffset, part.EndOffset, true);
            end = part.EndOffset;
        }
        Add(end, Document.TextLength, false);
        return pieces;
    }

    /// <summary>Opens the search bar on top of the text: it marks every hit, and F3 and Shift+F3 go through them.</summary>
    public void Search()
    {
        SearchPanel.Open();
        // Its text box exists once it has been laid out.
        Dispatcher.UIThread.Post(SearchPanel.Reactivate, DispatcherPriority.Loaded);
    }

    private sealed class BoldParts(LogView log) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (log.Decorations != null && line.Length > 0)
                ChangeLinePart(line.Offset, line.EndOffset, element => element.TextRunProperties.SetTextDecorations(log.Decorations));
            foreach (TextSegment part in log.bold.FindOverlappingSegments(line))
            {
                int start = Math.Max(part.StartOffset, line.Offset), end = Math.Min(part.EndOffset, line.EndOffset);
                if (start < end)
                    ChangeLinePart(start, end, element =>
                    {
                        Typeface face = element.TextRunProperties.Typeface;
                        element.TextRunProperties.SetTypeface(new Typeface(face.FontFamily, face.Style, FontWeight.Bold));
                    });
            }
        }
    }
}
