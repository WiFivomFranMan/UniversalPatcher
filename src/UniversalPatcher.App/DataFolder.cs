namespace UniversalPatcher.App;

/// <summary>
/// Finds the folder with XML, DB and the rest. The engine also writes there (settings, platform files),
/// so when the program sits somewhere read-only, such as /Applications or /opt, the files are copied
/// to the user's own data folder first.
/// </summary>
public static class DataFolder
{
    public static string Locate() =>
        Locate(AppContext.BaseDirectory,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniversalPatcher"));

    public static string Locate(string programFolder, string userFolder)
    {
        if (IsWritable(programFolder))
            return programFolder;
        CopyMissing(programFolder, userFolder);
        return userFolder;
    }

    /// <summary>Copies data files the user does not have yet. Existing ones are kept: they may have been edited.</summary>
    public static void CopyMissing(string programFolder, string userFolder)
    {
        foreach (string source in Directory.EnumerateFiles(programFolder, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(programFolder, source);
            string top = relative.Split(Path.DirectorySeparatorChar)[0];
            if (top is not ("XML" or "DB"))
                continue;
            string target = Path.Combine(userFolder, relative);
            if (File.Exists(target))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
            File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
        }
    }

    private static bool IsWritable(string folder)
    {
        string probe = Path.Combine(folder, ".write-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
