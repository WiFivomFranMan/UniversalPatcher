namespace UniversalPatcher.App;

internal enum FirstWindow { Launcher, Patcher }

/// <summary>What the command line and the settings ask for.</summary>
/// <param name="Problem">What to tell the user when something else opens than was asked for, or "".</param>
internal sealed record StartRequest(FirstWindow Window, IReadOnlyList<string> Files, int? WorkingMode, string Problem)
{
    /// <summary>
    /// Takes files to open, or the words the original takes: a working mode ("-" keeps the last one) and then a window.
    /// </summary>
    /// <remarks>The original crashes with the usage text when it does not know a word, and opens the Tuner when it does not know the second one.</remarks>
    public static StartRequest From(IReadOnlyList<string> args, UpatcherSettings.StartupUtil openInStartup)
    {
        FirstWindow usual = openInStartup == UpatcherSettings.StartupUtil.Patcher ? FirstWindow.Patcher : FirstWindow.Launcher;
        string missing = openInStartup is UpatcherSettings.StartupUtil.Tuner or UpatcherSettings.StartupUtil.Logger ? NotHere(openInStartup.ToString()) : "";
        if (args.Count == 0)
            return new(usual, [], null, missing);
        if (args.Any(IsFile))
            return new(FirstWindow.Patcher, args, null, "");

        string first = args[0].ToLowerInvariant();
        int? mode = first.Contains("tourist") ? 0 : first.Contains("basic") ? 1 : first.Contains("advanced") ? 2 : null;
        if (mode == null && first != "-")
            return new(usual, [], null, Unknown(args[0]));
        if (args.Count == 1)
            return new(usual, [], mode, missing);
        string second = args[1].ToLowerInvariant();
        return second.Contains("launcher") ? new(FirstWindow.Launcher, [], mode, "")
            : second.Contains("patcher") ? new(FirstWindow.Patcher, [], mode, "")
            : new[] { "Tuner", "Logger", "Serialport" }.FirstOrDefault(w => second.Contains(w.ToLowerInvariant())) is { } later ? new(FirstWindow.Launcher, [], mode, NotHere(later))
            : new(usual, [], mode, Unknown(args[1]));
    }

    /// <summary>A path that does not exist is taken for a file too, so the user is told that it is missing.</summary>
    private static bool IsFile(string arg) => File.Exists(arg) || !Words.Contains(arg.TrimStart('-', '/').ToLowerInvariant()) && (arg.Contains('/') || arg.Contains('\\') || Path.HasExtension(arg));
    private static readonly string[] Words = ["tourist", "basic", "advanced", "launcher", "patcher", "tuner", "logger"];

    private static string NotHere(string window) => $"The {window} window is not part of this version yet.";
    private static string Unknown(string word) => $"Unknown word on the command line: {word}. Give it files to open, or: [- | tourist | basic | advanced] [launcher | patcher]";
}
