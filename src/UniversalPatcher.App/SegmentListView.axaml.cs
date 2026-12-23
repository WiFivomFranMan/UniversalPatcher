using Avalonia.Controls;

namespace UniversalPatcher.App;

/// <summary>Segments of many files. A double click on one shows its file in the file manager.</summary>
public sealed partial class SegmentListView : DataGrid
{
    protected override Type StyleKeyOverride => typeof(DataGrid);

    /// <summary>The file of the double-clicked segment.</summary>
    public event Action<string>? FileWanted;

    public SegmentListView()
    {
        InitializeComponent();
        DoubleTapped += (_, e) =>
        {
            // Double clicks on a column title come here too, without a segment.
            if ((e.Source as Control)?.DataContext is StaticSegmentInfo segment)
                FileWanted?.Invoke(segment.FileName);
        };
    }
}
