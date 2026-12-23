using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input.Platform;

[assembly: AvaloniaTestApplication(typeof(UniversalPatcher.Tests.TestApp))]
// The engine keeps its state in static fields, as the original does, so tests run one at a time.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace UniversalPatcher.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .AfterSetup(_ => UseKeysOfThisSystem());

    /// <summary>The test windows know Ctrl+A on every system. A real window on a Mac has Cmd+A, so they get that too.</summary>
    private static void UseKeysOfThisSystem()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        // The ones that Avalonia's own Mac windows use. They are not meant for others, so the compiler does not know them.
        object apple = typeof(PlatformHotkeyConfiguration).GetProperty("Apple")!.GetValue(null)!, keys = Application.Current!.PlatformSettings!.HotkeyConfiguration;
        foreach (var setting in typeof(PlatformHotkeyConfiguration).GetProperties().Where(p => p.CanWrite))
            setting.SetValue(keys, setting.GetValue(apple));
    }
}

public static class Repo
{
    public static string Root { get; } = FindRoot();
    private static string FindRoot([CallerFilePath] string thisFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    /// <summary>A private copy of the data files, so tests never write into the repository.</summary>
    public static string CreateDataFolder()
    {
        string target = Path.Combine(Path.GetTempPath(), "up-tests-" + Guid.NewGuid().ToString("N"));
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "XML"), "*", SearchOption.AllDirectories)
            .Append(Path.Combine(Root, "DB", "cvn.sqlite")))
        {
            string copy = Path.Combine(target, Path.GetRelativePath(Root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        return target;
    }
}

/// <summary>The engine, initialised once for all tests on a private data folder.</summary>
public sealed class EngineFixture : IDisposable
{
    public string DataFolder { get; } = Repo.CreateDataFolder();
    public List<string> StartupLog { get; } = [];

    public EngineFixture()
    {
        HostServices.DataRoot = DataFolder;
        void Collect(object? sender, UPLogger.UPLogString e) => StartupLog.Add(e.LogText);
        Helpers.uPLogger.UpLogUpdated += Collect;
        Upatcher.InitializeEngine();
        Helpers.uPLogger.UpLogUpdated -= Collect;
    }

    /// <summary>
    /// Builds a synthetic image and opens it as the first file on a clean installation: opening a file can add
    /// platform files, extend GM-V6.txt and update the stock database, as in the original.
    /// </summary>
    public OpenedBin OpenSynthetic(string name)
    {
        RestoreDataFolder();
        string xml = Path.Combine(DataFolder, "XML");
        var synthetic = Testing.SyntheticBin.Cases(xml).Single(c => c.Name == name);
        string file = Path.Combine(DataFolder, "bins", synthetic.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, Testing.SyntheticBin.Build(xml, synthetic));
        // A window from an earlier test would be asked which controller of a package to open.
        var select = PhzFile.SelectControllerHandler;
        PhzFile.SelectControllerHandler = null;
        try { return new OpenedBin(file, synthetic.Image); }
        finally { PhzFile.SelectControllerHandler = select; }
    }

    /// <summary>The bytes of a synthetic image, without opening it.</summary>
    public byte[] Build(string name)
    {
        string xml = Path.Combine(DataFolder, "XML");
        return Testing.SyntheticBin.Build(xml, Testing.SyntheticBin.Cases(xml).Single(c => c.Name == name));
    }

    private readonly Dictionary<string, (DateTime Time, long Length)> shipped = [];

    private void RestoreDataFolder()
    {
        static (DateTime, long) Stamp(string file) => (File.GetLastWriteTimeUtc(file), new FileInfo(file).Length);
        bool first = shipped.Count == 0, xmlChanged = false;
        foreach (string file in Directory.GetFiles(Path.Combine(DataFolder, "XML"), "*", SearchOption.AllDirectories)
            .Append(Path.Combine(DataFolder, "DB", "cvn.sqlite")))
        {
            string original = Path.Combine(Repo.Root, Path.GetRelativePath(DataFolder, file));
            if (first && File.Exists(original))
            {
                File.Copy(original, file, true);
                shipped[file] = Stamp(file);
            }
            else if (!shipped.TryGetValue(file, out var stamp))
            {
                File.Delete(file);
                xmlChanged = true;
            }
            else if (stamp != Stamp(file))
            {
                File.Copy(original, file, true);
                shipped[file] = Stamp(file);
                if (file.EndsWith(".sqlite"))
                    Upatcher.cvnDB.LoadDB();
                xmlChanged = true;
            }
        }
        if (first)
            Upatcher.cvnDB.LoadDB();
        if (first || xmlChanged)
            XmlPaths.Rebuild();
        Upatcher.BadChkFileList.Clear();
        Upatcher.SegmentList.Clear();
    }

    public void Dispose() => Directory.Delete(DataFolder, true);
}

public sealed class OpenedBin : IDisposable
{
    private readonly System.Text.StringBuilder log = new();
    public string Path { get; }
    public PcmFile Pcm { get; }
    public string Log => log.ToString();
    public bool Recording { get; set; } = true;
    public int Image { get; }
    private readonly bool keepFile;

    public OpenedBin(string path, int image = 0, bool keepFile = false)
    {
        Path = path;
        Image = image;
        this.keepFile = keepFile;
        Helpers.uPLogger.UpLogUpdated += Record;
        Pcm = new PcmFile(path, true, "", image);
        Recording = false;
    }

    private void Record(object? sender, UPLogger.UPLogString e)
    {
        if (Recording)
            log.Append(e.LogText);
    }

    public void Dispose()
    {
        Helpers.uPLogger.UpLogUpdated -= Record;
        if (!keepFile)
            File.Delete(Path);
    }
}

[Xunit.CollectionDefinition(Name)]
public sealed class EngineCollection : Xunit.ICollectionFixture<EngineFixture>
{
    public const string Name = "Engine";
}
