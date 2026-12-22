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
            // A file on the command line opens at startup, so the program works with "Open with".
            window.Start(DataFolder.Locate(), desktop.Args?.FirstOrDefault(File.Exists));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
