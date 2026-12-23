using System.Diagnostics;

namespace UniversalPatcher.App;

/// <summary>Shows a file in the system's own file manager.</summary>
internal static class FileManager
{
    /// <summary>Starts a program and gives its exit code. Replaced in tests.</summary>
    internal static Func<ProcessStartInfo, Task<int>> Run { get; set; } = async start =>
    {
        using Process process = Process.Start(start) ?? throw new IOException(start.FileName + " did not start.");
        await process.WaitForExitAsync();
        return process.ExitCode;
    };

    /// <summary>Opens the folder of a file with the file selected, or only the folder when the file is gone.</summary>
    /// <exception cref="IOException">The folder is gone, or there is no file manager.</exception>
    public static async Task RevealAsync(string file)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        if (!Directory.Exists(folder))
            throw new IOException("This folder does not exist any more: " + folder);
        try
        {
            foreach (ProcessStartInfo start in Commands(file, folder, File.Exists(file), OperatingSystem.IsWindows(), OperatingSystem.IsMacOS()))
                // Explorer reports 1 although it did what was asked.
                if (await Run(start) == 0 || OperatingSystem.IsWindows())
                    return;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new IOException("The folder could not be opened: " + ex.Message, ex);
        }
        throw new IOException("The folder could not be opened: " + folder);
    }

    /// <summary>What to start, best first. The next one is for when that fails.</summary>
    internal static IEnumerable<ProcessStartInfo> Commands(string file, string folder, bool exists, bool windows, bool mac)
    {
        if (windows)
            // Explorer wants the quotes around the path only.
            yield return exists ? new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") : new ProcessStartInfo("explorer.exe", $"\"{folder}\"");
        else if (mac)
            yield return exists ? new ProcessStartInfo("open", ["-R", file]) : new ProcessStartInfo("open", [folder]);
        else
        {
            if (exists)
                // Files, Dolphin, Nemo and others answer this. A comma would end the address.
                yield return new ProcessStartInfo("dbus-send", ["--session", "--print-reply", "--dest=org.freedesktop.FileManager1", "/org/freedesktop/FileManager1",
                    "org.freedesktop.FileManager1.ShowItems", "array:string:" + new Uri(file).AbsoluteUri.Replace(",", "%2C"), "string:"]) { RedirectStandardOutput = true, RedirectStandardError = true };
            yield return new ProcessStartInfo("xdg-open", [folder]);
        }
    }
}
