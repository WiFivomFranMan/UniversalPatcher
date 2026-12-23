using System.Reflection;
using System.Runtime.InteropServices;

namespace UniversalPatcher.App;

/// <summary>Keeps the details of an error nobody expected, for whoever has to find the cause. The original puts them into the event log of Windows.</summary>
internal static class ErrorReport
{
    public static string FileName => Path.Combine(HostServices.DataRoot, "Log", "errors.txt");

    /// <returns>What to tell the user.</returns>
    public static string Save(Exception error)
    {
        string message = "Something went wrong: " + error.Message + Environment.NewLine + Environment.NewLine;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            string version = typeof(ErrorReport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            File.AppendAllText(FileName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  Universal Patcher {version}, {RuntimeInformation.OSDescription}, {RuntimeInformation.FrameworkDescription}\r\n"
                + error.ToString().ReplaceLineEndings("\r\n") + "\r\n\r\n");
            return message + "The details are in " + FileName + ".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return message + "The details could not be stored (" + ex.Message + "):" + Environment.NewLine + error;
        }
    }
}
