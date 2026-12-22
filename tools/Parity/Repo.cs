using System.Text.RegularExpressions;

namespace Parity;

/// <summary>
/// The files the tool looks at, keyed by forward-slash path relative to the repository root.
/// Everything works on this dictionary, so the self test can run on in-memory fixtures.
/// </summary>
public sealed class Repo
{
    public const string LedgerDir = "docs/port/ledger/";
    public const string MilestoneFile = "docs/port/milestones.csv";
    public const string AllowFile = "docs/port/stub-allow.csv";
    public const string RemovedFile = LedgerDir + "_removed.csv";
    public const string LegacyProject = "Source/UniversalPatcher.csproj";

    public SortedDictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>Legacy files that are part of the original application's build.</summary>
    public List<string> LegacyFiles { get; } = new();

    /// <summary>Compile entries of the legacy project that do not exist on disk.</summary>
    public List<string> MissingLegacyFiles { get; } = new();

    /// <summary>.cs files in Source/ that the original project does not compile (dead code).</summary>
    public List<string> UncompiledLegacyFiles { get; } = new();

    /// <summary>Legacy files compiled into the new projects through links in src/.</summary>
    public HashSet<string> LinkedLegacyFiles { get; } = new(StringComparer.Ordinal);

    /// <summary>Conditional symbols the new projects define; shared legacy files are read the way those projects compile them.</summary>
    public HashSet<string> NewSymbols { get; } = new(StringComparer.Ordinal);

    /// <summary>Conditional symbols the original project defines.</summary>
    public HashSet<string> LegacySymbols { get; } = new(StringComparer.Ordinal);

    public static string FindRoot(string? start = null)
    {
        for (var dir = new DirectoryInfo(start ?? Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Source", "UniversalPatcher.csproj")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Run this inside the UniversalPatcher repository, or pass --root <folder>.");
    }

    public static Repo Load(string root)
    {
        var repo = new Repo();
        repo.AddTree(root, "Source", ".cs", ".resx", ".csproj");
        repo.AddTree(root, "UpTools", ".cpp", ".h");
        repo.AddTree(root, "src", ".cs", ".axaml", ".xaml", ".csproj", ".props", ".targets", ".projitems");
        repo.AddTree(root, "tests", ".cs");
        repo.AddTree(root, "docs/port", ".csv");
        string scriptDoc = Path.Combine(root, "Script_Commands.txt");
        if (File.Exists(scriptDoc))
            repo.Files["Script_Commands.txt"] = File.ReadAllText(scriptDoc);
        repo.Resolve();
        return repo;
    }

    private void AddTree(string root, string folder, params string[] extensions)
    {
        string full = Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(full))
            return;
        foreach (string file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Split('/').Any(p => p is "bin" or "obj" or "packages"))
                continue;
            if (extensions.Contains(Path.GetExtension(rel).ToLowerInvariant()))
                Files[rel] = File.ReadAllText(file);
        }
    }

    /// <summary>Works out which legacy files are built, and which of them the new projects link to.</summary>
    public void Resolve()
    {
        var onDisk = Files.Keys.Where(k => k.StartsWith("Source/") && k.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(k => k, StringComparer.OrdinalIgnoreCase);
        if (Files.TryGetValue(LegacyProject, out string? project))
        {
            LegacySymbols.UnionWith(Constants(project));
            foreach (Match m in Regex.Matches(project, "<Compile\\s+Include=\"([^\"]+)\""))
            {
                string path = "Source/" + m.Groups[1].Value.Replace('\\', '/');
                // The project was written on Windows: some entries differ from the file name only by case.
                if (onDisk.TryGetValue(path, out string? actual))
                    LegacyFiles.Add(actual);
                else
                    MissingLegacyFiles.Add(path);
            }
        }
        LegacyFiles.Sort(StringComparer.Ordinal);
        UncompiledLegacyFiles.AddRange(onDisk.Values.Except(LegacyFiles).OrderBy(x => x, StringComparer.Ordinal));

        foreach (var (path, text) in Files.Where(f => f.Key.StartsWith("src/") && Regex.IsMatch(f.Key, @"\.(csproj|props|targets|projitems)$")))
        {
            string folder = path[..(path.LastIndexOf('/') + 1)];
            NewSymbols.UnionWith(Constants(text));
            foreach (Match m in Regex.Matches(text, "<Compile\\s+(Include|Remove)=\"([^\"]+)\""))
            {
                foreach (string part in m.Groups[2].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    string pattern = part.Replace('\\', '/').Replace("$(MSBuildThisFileDirectory)", folder);
                    // $(LegacySource)-style properties: resolve anything that ends in .../Source/x to the legacy tree.
                    int at = pattern.IndexOf("Source/", StringComparison.Ordinal);
                    string full = pattern.Contains("$(") && at >= 0 ? pattern[at..]
                        : pattern.StartsWith("$(") ? "Source/" + pattern[(pattern.IndexOf(')') + 1)..].TrimStart('/')
                        : Normalize(pattern.StartsWith(folder) ? pattern : folder + pattern);
                    var regex = Glob(full);
                    var hits = LegacyFiles.Where(f => regex.IsMatch(f)).ToList();
                    if (m.Groups[1].Value == "Include") LinkedLegacyFiles.UnionWith(hits);
                    else LinkedLegacyFiles.ExceptWith(hits);
                }
            }
        }
    }

    private static IEnumerable<string> Constants(string project) => Regex.Matches(project, "<DefineConstants[^>]*>([^<]*)<")
        .SelectMany(d => d.Groups[1].Value.Split(';', ',')).Select(s => s.Trim()).Where(s => s != "" && !s.Contains('$'));

    public static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (string p in path.Split('/'))
        {
            if (p == ".." && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            else if (p.Length > 0 && p != "." && p != "..") parts.Add(p);
        }
        return string.Join('/', parts);
    }

    public static Regex Glob(string pattern)
    {
        string r = Regex.Escape(pattern).Replace(@"\*\*/", "(.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new Regex("^" + r + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
