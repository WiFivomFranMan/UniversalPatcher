using CommunityToolkit.Mvvm.ComponentModel;

namespace UniversalPatcher.App;

/// <summary>A file in the "Select files" window.</summary>
public sealed partial class FileItem(FileInfo file) : ObservableObject
{
    [ObservableProperty] private bool isChecked;
    public string Path { get; } = file.FullName;
    public string Name { get; } = file.Name;
    public string Folder { get; } = file.DirectoryName ?? "";
    public long Size { get; } = file.Length;
}

/// <summary>Lists the files of a folder to choose from, as the original's frmFileSelection.</summary>
/// <param name="extensions">Separated by ';', for example ".upx;.xml".</param>
public sealed partial class FileSelection(string extensions = ".bin") : ObservableObject
{
    private int request;

    [ObservableProperty] private string folder = "";
    [ObservableProperty] private bool includeSubfolders;
    [ObservableProperty] private bool includeCustomFileTypes = true;
    [ObservableProperty] private bool selectAll;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChecked))] private string status = "";
    [ObservableProperty] private IReadOnlyList<FileItem> files = [];

    public IReadOnlyList<string> Checked => Files.Where(f => f.IsChecked).Select(f => f.Path).ToList();
    public bool HasChecked => Files.Any(f => f.IsChecked);

    /// <summary>Lists another folder, or the same one again. When called again before it is done, only the last call counts.</summary>
    public async Task LoadAsync(string newFolder)
    {
        int mine = ++request;
        Folder = newFolder == "" ? HostServices.DataRoot : newFolder;
        Show([]);
        // Ticks are for files the user has seen, so they do not carry over to another list.
        SelectAll = false;
        Status = "Listing files…";
        (string from, bool subfolders, string[] wanted) = (Folder, IncludeSubfolders, Extensions());
        List<FileItem> found = [];
        string problem = await Task.Run(() =>
        {
            try
            {
                found = List(from, subfolders, wanted);
                return "";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return ex.Message;
            }
        });
        if (mine != request)
            return;
        Show(found);
        if (problem != "")
            Status = problem;
    }

    private void Show(IReadOnlyList<FileItem> items)
    {
        foreach (FileItem item in items)
            item.PropertyChanged += (_, _) => Count();
        Files = items;
        Count();
    }

    private void Count()
    {
        Status = Files.Count == 0 ? "No files of this type here" : $"{Files.Count(f => f.IsChecked)} of {Files.Count} selected";
        OnPropertyChanged(nameof(HasChecked));
    }

    async partial void OnIncludeSubfoldersChanged(bool value) => await LoadAsync(Folder);
    async partial void OnIncludeCustomFileTypesChanged(bool value) => await LoadAsync(Folder);

    partial void OnSelectAllChanged(bool value)
    {
        foreach (FileItem file in Files)
            file.IsChecked = value;
    }

    private string[] Extensions()
    {
        IEnumerable<string> wanted = extensions.Split(';');
        // The original looks for "." + "*.hex" here, which no file has: the types are stored the way file windows want them.
        if (IncludeCustomFileTypes && Upatcher.fileTypeList != null)
            wanted = wanted.Concat(Upatcher.fileTypeList.SelectMany(t => (t.Extension ?? "").Split(';')).Select(p => "." + p[(p.LastIndexOf('.') + 1)..]));
        return wanted.Select(e => e.Trim()).Where(e => e.Length > 1).ToArray();
    }

    private static List<FileItem> List(string folder, bool subfolders, string[] extensions) =>
        new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = subfolders, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System })
            .Where(f => extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f.FullName, StringComparer.CurrentCultureIgnoreCase).Select(f => new FileItem(f)).ToList();
}
