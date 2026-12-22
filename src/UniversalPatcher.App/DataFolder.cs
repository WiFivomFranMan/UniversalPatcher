namespace UniversalPatcher.App;

/// <summary>
/// Finds the folder with XML, DB and the rest. The engine also writes there (settings, platform files),
/// so when the program sits somewhere read-only, such as /Applications or /opt, the files are copied
/// to the user's own data folder first.
/// </summary>
public static class DataFolder
{
    /// <summary>Remembers which files were copied and what they looked like then, to tell updates from user edits.</summary>
    private const string RecordFile = "installed-files.txt";

    public static string Locate()
    {
        // DoNotVerify: on a new Linux account ~/.local/share does not exist yet, and .NET would return "".
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return Locate(AppContext.BaseDirectory, local == "" ? "" : Path.Combine(local, "UniversalPatcher"));
    }

    public static string Locate(string programFolder, string userFolder)
    {
        if (IsWritable(programFolder))
            return programFolder;
        if (!Path.IsPathFullyQualified(userFolder))
            throw new DirectoryNotFoundException("The program folder cannot be written to, and this user account has no folder for application data.");
        foreach (string kept in Update(programFolder, userFolder))
            Helpers.Logger("Not updated, because it was changed on this computer: " + kept);
        return userFolder;
    }

    /// <summary>
    /// Brings the user's copy of the data files up to date. A file that changed since it was copied belongs to
    /// the user (or the engine: opening a bin can add to GM-V6.txt and the database) and is left alone.
    /// </summary>
    /// <returns>Files that have a newer version in the program folder, but were left alone.</returns>
    public static IReadOnlyList<string> Update(string programFolder, string userFolder)
    {
        string recordPath = Path.Combine(userFolder, RecordFile);
        var record = File.Exists(recordPath)
            ? File.ReadLines(recordPath).Select(l => l.Split('\t')).Where(p => p.Length == 3).DistinctBy(p => p[0]).ToDictionary(p => p[0], p => (Shipped: p[1], Copy: p[2]))
            : [];
        var kept = new List<string>();
        bool changed = false;
        foreach (string source in new[] { "XML", "DB" }.Select(d => Path.Combine(programFolder, d)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)))
        {
            string relative = Path.GetRelativePath(programFolder, source), target = Path.Combine(userFolder, relative), shipped = Stamp(source);
            bool known = record.TryGetValue(relative, out var last);
            if (File.Exists(target))
            {
                if (known && last.Shipped == shipped)
                    continue;
                if (!known || last.Copy != Stamp(target))
                {
                    bool same = File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(source));
                    if (!same)
                        kept.Add(relative);
                    record[relative] = (shipped, same ? Stamp(target) : known ? last.Copy : "");
                    changed = true;
                    continue;
                }
            }
            Copy(source, target);
            record[relative] = (shipped, Stamp(target));
            changed = true;
        }
        if (changed)
            File.WriteAllLines(recordPath, record.Select(r => $"{r.Key}\t{r.Value.Shipped}\t{r.Value.Copy}"));
        return kept;
    }

    private static string Stamp(string file)
    {
        var info = new FileInfo(file);
        return info.Length + ":" + info.LastWriteTimeUtc.Ticks;
    }

    /// <summary>Copies under another name first, so a copy that was cut short is never taken for the real file.</summary>
    private static void Copy(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temporary = target + ".copying";
        if (File.Exists(temporary))
            File.Delete(temporary);
        File.Copy(source, temporary);
        File.SetAttributes(temporary, File.GetAttributes(temporary) & ~FileAttributes.ReadOnly);
        File.Move(temporary, target, true);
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
