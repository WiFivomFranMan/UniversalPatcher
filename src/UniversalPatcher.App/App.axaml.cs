using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace UniversalPatcher.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override async void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;
        // "Open with" on Windows and Linux passes the file on the command line. macOS sends an event instead,
        // and only to programs packaged as an .app, which is part of milestone M8.
        var shell = new Shell(DataFolder.Locate);
        shell.CatchErrors();
        await shell.StartAsync(desktop.Args ?? []);
    }
}
