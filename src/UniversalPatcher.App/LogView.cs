using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace UniversalPatcher.App;

/// <summary>A piece of log text as the engine sends it, not always a whole line.</summary>
public sealed record LogPiece(string Text, bool Bold = false, bool StartsLine = false);

/// <summary>Read-only text with bold parts. Only draws what is visible, so a long log stays fast.</summary>
public sealed class LogView : TextEditor
{
    private readonly TextSegmentCollection<TextSegment> bold;

    public LogView()
    {
        IsReadOnly = true;
        WordWrap = true;
        ShowLineNumbers = false;
        // Otherwise the end is an empty page below the last line.
        Options.AllowScrollBelowDocument = false;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Document.UndoStack.SizeLimit = 0;
        bold = new TextSegmentCollection<TextSegment>(Document);
        TextArea.TextView.LineTransformers.Add(new BoldParts(bold));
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
        // The end is only known when the new lines have been laid out.
        Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
    }

    private sealed class BoldParts(TextSegmentCollection<TextSegment> bold) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            foreach (TextSegment part in bold.FindOverlappingSegments(line))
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
