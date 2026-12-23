using Avalonia;

namespace UniversalPatcher.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Errors outside of the windows end the program. This keeps the reason.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.Error.WriteLine(ErrorReport.Save((Exception)e.ExceptionObject));
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
