namespace Parity;

/// <summary>One thing the original application does. Columns up to Hash are generated; the rest is filled in while porting.</summary>
public sealed class Row
{
    public static readonly string[] Header =
    {
        "id", "status", "text", "path", "form", "control", "event", "handler", "legacy", "lines", "hash",
        "impl", "test", "approved_by", "verified", "notes"
    };
    public static readonly string[] Statuses = { "todo", "partial", "done", "blocked", "dropped" };

    public string Id = "", Status = "todo", Text = "", Path = "", Form = "", Control = "", Event = "", Handler = "";
    public string Legacy = "", Lines = "", Hash = "", Impl = "", Test = "", ApprovedBy = "", Verified = "", Notes = "";

    /// <summary>Ledger file name without extension: the form or class for UI items, "_kind" for the rest.</summary>
    public string Group = "";

    public string Kind => Id.Contains(':') ? Id[..Id.IndexOf(':')] : "";
    public bool HasWork => Status != "todo" || Impl != "" || Test != "" || Notes != "";
    public string LegacyFile => Legacy.Contains(':') ? Legacy[..Legacy.LastIndexOf(':')] : Legacy;

    public string[] ToFields() => new[]
    {
        Id, Status, Text, Path, Form, Control, Event, Handler, Legacy, Lines, Hash, Impl, Test, ApprovedBy, Verified, Notes
    };

    public static Row From(Dictionary<string, string> d, string group)
    {
        string G(string k) => d.TryGetValue(k, out var v) ? v.Trim() : "";
        return new Row
        {
            Id = G("id"), Status = G("status"), Text = G("text"), Path = G("path"), Form = G("form"), Control = G("control"),
            Event = G("event"), Handler = G("handler"), Legacy = G("legacy"), Lines = G("lines"), Hash = G("hash"),
            Impl = G("impl"), Test = G("test"), ApprovedBy = G("approved_by"), Verified = G("verified"), Notes = G("notes"), Group = group
        };
    }

    public void TakeWorkFrom(Row old)
    {
        Status = old.Status; Impl = old.Impl; Test = old.Test; ApprovedBy = old.ApprovedBy; Verified = old.Verified; Notes = old.Notes;
    }
}

public static class Ledger
{
    public static List<Row> Read(Repo repo, bool removed = false)
    {
        var rows = new List<Row>();
        foreach (var (path, text) in repo.Files.Where(f => f.Key.StartsWith(Repo.LedgerDir) && f.Key.EndsWith(".csv")))
        {
            if ((path == Repo.RemovedFile) != removed)
                continue;
            string group = path[Repo.LedgerDir.Length..^4];
            rows.AddRange(Csv.ParseTable(text).Select(d => Row.From(d, group)));
        }
        return rows;
    }

    /// <summary>Merges a fresh inventory into the ledger. Work already recorded is kept by id; items that vanished go to _removed.csv.</summary>
    public static (Dictionary<string, string> files, List<Row> added, List<Row> gone, List<Row> changed) Merge(Repo repo, List<Row> fresh)
    {
        var old = Read(repo).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var removed = Read(repo, removed: true).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var added = new List<Row>();
        var changed = new List<Row>();
        foreach (Row r in fresh)
        {
            if (old.TryGetValue(r.Id, out Row? o))
            {
                r.TakeWorkFrom(o);
                if (o.HasWork && o.Hash != r.Hash)
                    changed.Add(r);
            }
            else
            {
                if (removed.Remove(r.Id, out Row? back))
                    r.TakeWorkFrom(back);
                added.Add(r);
            }
        }
        var ids = fresh.Select(r => r.Id).ToHashSet();
        var gone = old.Values.Where(r => !ids.Contains(r.Id)).ToList();
        foreach (Row g in gone)
            removed[g.Id] = g;

        var files = fresh.GroupBy(r => r.Group).ToDictionary(g => Repo.LedgerDir + g.Key + ".csv", g => Render(g));
        if (removed.Count > 0)
            files[Repo.RemovedFile] = Render(removed.Values);
        return (files, added, gone, changed);
    }

    public static string Render(IEnumerable<Row> rows) =>
        Csv.Write(Row.Header, rows.OrderBy(r => KindOrder(r.Kind)).ThenBy(r => r.Id, StringComparer.Ordinal).Select(r => r.ToFields()));

    public static int KindOrder(string kind) => Array.IndexOf(Kinds, kind) is var i && i >= 0 ? i : 99;

    public static readonly string[] Kinds =
        { "form", "action", "control", "cli", "script", "setting", "format", "device", "method", "event", "native", "engine" };

    /// <summary>Kinds a user of the application would notice, as opposed to code that is traced for completeness.</summary>
    public static readonly string[] UserFacing = { "form", "action", "control", "cli", "script", "setting", "format", "device" };
}

/// <summary>
/// First matching rule wins. "match" is an item id with * wildcards, or "group:" ledger file, "file:" original source file (engine classes),
/// or "path:Form/Menu or tab*" to pick part of a window.
/// </summary>
public sealed record MilestoneRule(string Milestone, string Match, string Area)
{
    private readonly System.Text.RegularExpressions.Regex _regex = new("^" + System.Text.RegularExpressions.Regex.Escape(
        Match.StartsWith("group:") ? Match[6..] : Match.StartsWith("file:") || Match.StartsWith("path:") ? Match[5..] : Match).Replace(@"\*", ".*") + "$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // "file:" places engine classes only: settings, script commands and so on have rules of their own.
    public bool IsMatch(Row r) => (!Match.StartsWith("file:") || r.Kind == "engine") && _regex.IsMatch(
        Match.StartsWith("group:") ? r.Group : Match.StartsWith("file:") ? r.LegacyFile : Match.StartsWith("path:") ? r.Form + "/" + r.Path : r.Id);
}

public static class Milestones
{
    public static readonly string[] Names = { "M0", "M1", "M2", "M3", "M4", "M5", "M6", "M7", "M8" };

    public static List<MilestoneRule> Read(Repo repo) =>
        repo.Files.TryGetValue(Repo.MilestoneFile, out string? text)
            ? Csv.ParseTable(text).Select(d => new MilestoneRule(d["milestone"], d["match"], d["area"])).ToList()
            : new();

    public static MilestoneRule? Find(List<MilestoneRule> rules, Row r) => rules.FirstOrDefault(x => x.IsMatch(r));
}
