using Avalonia.Platform.Storage;

namespace UniversalPatcher.App;

/// <summary>The system's own file windows, asked for the way the engine does it.</summary>
internal static class FilePicker
{
    /// <returns>The chosen paths, or nothing when the user cancelled.</returns>
    /// <exception cref="IOException">There is no such window, or what was chosen is not in a folder on this computer.</exception>
    public static async Task<IReadOnlyList<string>> PickAsync(IStorageProvider storage, FilePickRequest request)
    {
        IReadOnlyList<IStorageItem> picked;
        try
        {
            IStorageFolder? start = Directory.Exists(request.InitialFolder) ? await storage.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(request.InitialFolder))) : null;
            var types = FileTypes(request.Filter, OperatingSystem.IsLinux());
            picked = request.Mode switch
            {
                FilePickMode.Folder => await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = request.Title, SuggestedStartLocation = start }),
                FilePickMode.Save => await storage.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = request.Title, SuggestedStartLocation = start, SuggestedFileName = request.FileName, FileTypeChoices = types,
                    DefaultExtension = DefaultExtension(request), ShowOverwritePrompt = true
                }) is { } file ? [file] : [],
                _ => await storage.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = request.Title, SuggestedStartLocation = start, SuggestedFileName = request.FileName, FileTypeFilter = types,
                    AllowMultiple = request.Mode == FilePickMode.OpenMultiple
                })
            };
        }
        catch (Exception ex)
        {
            // For example a Linux desktop without a file chooser service.
            throw new IOException("The file window could not be opened: " + ex.Message, ex);
        }
        return picked.Select(LocalPath).ToList();
    }

    public static string LocalPath(IStorageItem item) => item.TryGetLocalPath()
        ?? throw new IOException(item.Name + " is not in a folder this program can use. Choose a folder on this computer.");

    /// <summary>The extension of the suggested name, or else the first one of the file types.</summary>
    private static string DefaultExtension(FilePickRequest request) =>
        (Path.GetExtension(request.FileName) is { Length: > 0 } own ? own : Path.GetExtension(request.Filter.Split('|', ';').ElementAtOrDefault(1) ?? "")).TrimStart('.', '*');

    /// <summary>Turns "Description|*.a;*.b|Description|*.*" into file types.</summary>
    /// <param name="caseSensitive">File windows on Linux do not list TUNE.BIN for "*.bin".</param>
    internal static List<FilePickerFileType> FileTypes(string filter, bool caseSensitive)
    {
        string[] parts = filter.Split('|');
        var types = new List<FilePickerFileType>();
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            string[] patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (patterns.Contains("*.*"))
                patterns = ["*"];
            else if (caseSensitive)
                patterns = patterns.Concat(patterns.Select(p => p.ToUpperInvariant())).Distinct().ToArray();
            // macOS knows none of these extensions, so there every file can be chosen.
            types.Add(new FilePickerFileType(parts[i]) { Patterns = patterns, AppleUniformTypeIdentifiers = ["public.data"] });
        }
        return types;
    }
}
