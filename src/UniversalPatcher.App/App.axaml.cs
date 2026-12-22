using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace UniversalPatcher.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            // "Open with" on Windows and Linux passes the file on the command line. macOS sends an event instead,
            // and only to programs packaged as an .app, which is part of milestone M8.
            window.Start(DataFolder.Locate, desktop.Args ?? []);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
