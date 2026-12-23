using System.Windows.Forms;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace UniversalPatcher.App;

/// <summary>Opens a window where and how it was closed the last time, while "Remember window size" is on.</summary>
internal sealed class WindowPlacement
{
    private readonly Window window;
    private Avalonia.Size size;
    private PixelPoint place;
    private readonly DispatcherTimer quiet = new() { Interval = TimeSpan.FromMilliseconds(500) };
    /// <summary>The window has had its size and place for a moment: after it opened and after every change.</summary>
    public event Action? Settled;

    /// <summary>Call before the window is shown.</summary>
    public WindowPlacement(Window window, System.Drawing.Size lastSize, System.Drawing.Point lastPlace, FormWindowState lastState)
    {
        this.window = window;
        if (Upatcher.AppSettings.MainWindowPersistence && lastSize is { Width: > 0, Height: > 0 })
        {
            (window.Width, window.Height) = (Math.Max(lastSize.Width, window.MinWidth), Math.Max(lastSize.Height, window.MinHeight));
            var corner = new PixelPoint(lastPlace.X, lastPlace.Y);
            // The screen it was on may be gone.
            if (window.Screens.All.Any(s => s.WorkingArea.Contains(corner)))
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Position = corner;
            }
            if (lastState == FormWindowState.Maximized)
                window.WindowState = WindowState.Maximized;
        }
        (size, place) = (new Avalonia.Size(window.Width, window.Height), window.Position);
        window.Resized += (_, _) => RememberSoon();
        window.PositionChanged += (_, _) => RememberSoon();
        window.Opened += (_, _) => RememberSoon();
        window.Closing += (_, _) => Remember();
        quiet.Tick += (_, _) =>
        {
            Remember();
            Settled?.Invoke();
        };
    }

    /// <summary>The system reports the new size and place first, and only then that the window is maximized or minimized.</summary>
    private void RememberSoon()
    {
        quiet.Stop();
        quiet.Start();
    }

    /// <summary>A maximized window keeps the size it goes back to.</summary>
    private void Remember()
    {
        quiet.Stop();
        if (window.WindowState == WindowState.Normal)
            (size, place) = (window.ClientSize, window.Position);
    }

    public System.Drawing.Size Size => new((int)size.Width, (int)size.Height);
    public System.Drawing.Point Place => new(place.X, place.Y);
    public FormWindowState State => window.WindowState == WindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
}
