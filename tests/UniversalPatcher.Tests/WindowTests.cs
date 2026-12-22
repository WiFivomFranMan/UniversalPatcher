using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniversalPatcher.App;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>Drives the real window, drawn off-screen, and keeps screenshots in artifacts/screenshots.</summary>
[Collection(EngineCollection.Name)]
public sealed class WindowTests(EngineFixture engine)
{
    private async Task<MainWindow> ShowAsync(string? file)
    {
        var window = new MainWindow();
        window.Show();
        await window.ViewModel.InitializeAsync(engine.DataFolder);
        Assert.True(window.ViewModel.IsReady, window.ViewModel.Status);
        if (file != null)
            await window.ViewModel.OpenAsync(file);
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Screenshot(Window window, string name)
    {
        string folder = Path.Combine(Repo.Root, "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public async Task Empty_window_offers_to_open_a_file()
    {
        var window = await ShowAsync(null);
        Assert.True(Find<Button>(window, "OpenButton").IsEffectivelyEnabled);
        Assert.Equal("No file open", Find<TextBlock>(window, "FileNameText").Text);
        Screenshot(window, "start");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Unknown_file_says_so_instead_of_showing_an_empty_list()
    {
        string file = Path.Combine(engine.DataFolder, "random.bin");
        byte[] data = new byte[0x80000];
        new Random(1).NextBytes(data);
        File.WriteAllBytes(file, data);

        var window = await ShowAsync(file);
        Assert.True(Find<TextBlock>(window, "NotRecognisedText").IsEffectivelyVisible);
        Assert.Equal("random.bin", Find<TextBlock>(window, "FileNameText").Text);
        Screenshot(window, "unknown-file");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Missing_file_is_reported_and_the_window_stays_usable()
    {
        var window = await ShowAsync(Path.Combine(engine.DataFolder, "nope.bin"));
        Assert.StartsWith("Could not open nope.bin", Find<TextBlock>(window, "StatusText").Text);
        Assert.True(window.ViewModel.CanOpen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Segments_and_checksums_of_a_good_file_are_listed()
    {
        using var bin = engine.OpenSynthetic("p01-p59-good");
        var window = await ShowAsync(bin.Path);
        Assert.Contains("P01-P59", Find<TextBlock>(window, "SummaryText").Text);
        Assert.Contains("12560546", Find<TextBlock>(window, "SummaryText").Text);
        Assert.StartsWith("Checksums match in all", Find<TextBlock>(window, "ChecksumText").Text);
        var grid = Find<DataGrid>(window, "SegmentGrid");
        Assert.True(grid.IsEffectivelyVisible);
        Assert.Equal(9, ((IEnumerable<SegmentRow>)grid.ItemsSource).Count());
        var shown = grid.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("EngineCal", shown);
        Assert.Contains("12548140", shown);
        Assert.Contains("OK  2BC7", shown);
        Screenshot(window, "good-file");
        window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();
        Screenshot(window, "good-file-dark");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Checksum_mismatch_is_shown_with_both_values()
    {
        using var bin = engine.OpenSynthetic("e38-badsum");
        var window = await ShowAsync(bin.Path);
        Assert.StartsWith("Checksum mismatch in", Find<TextBlock>(window, "ChecksumText").Text);
        var row = window.ViewModel.Rows.First(r => r.Checksum1.IsFail);
        Assert.Matches("^Mismatch  [0-9A-F]+, should be [0-9A-F]+$", row.Checksum1.Text);
        Assert.Contains(row.Checksum1.Text, Find<DataGrid>(window, "SegmentGrid").GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Screenshot(window, "checksum-mismatch");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Two_matching_platforms_are_named_in_the_log()
    {
        using var bin = engine.OpenSynthetic("e40-multimatch");
        var window = await ShowAsync(bin.Path);
        Assert.Contains("could not be loaded", Find<TextBlock>(window, "NotRecognisedText").Text);
        Assert.Contains(window.ViewModel.Log, l => l.Text.Contains("More than one platform matches") && l.Text.Contains("e40.xml") && l.Text.Contains("p01-p59.xml"));
        window.Close();
    }
}
