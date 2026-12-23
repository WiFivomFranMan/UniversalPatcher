using Avalonia.Controls;
using Avalonia.Threading;

namespace UniversalPatcher.App;

/// <summary>Picture, name and progress while the program loads its definitions. Closes by itself.</summary>
public sealed partial class SplashWindow : Window
{
    private readonly DispatcherTimer timer = new();

    public SplashWindow() : this(4) { }

    /// <param name="seconds">How long it stays. The setting SplashShowTime is 0 for users who do not want to see it.</param>
    public SplashWindow(int seconds)
    {
        InitializeComponent();
        timer.Interval = TimeSpan.FromSeconds(Math.Max(0, seconds));
        timer.Tick += (_, _) => Close();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        HostServices.StartupProgress += OnProgress;
        timer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        timer.Stop();
        HostServices.StartupProgress -= OnProgress;
    }

    /// <summary>Called from the thread that loads the definitions.</summary>
    private void OnProgress(string text) => Dispatcher.UIThread.Post(() =>
    {
        ProgressText.Text = string.IsNullOrEmpty(ProgressText.Text) ? text : ProgressText.Text + "\n" + text;
        ProgressScroll.ScrollToEnd();
    });
}
