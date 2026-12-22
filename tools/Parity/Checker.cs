using System.Text.RegularExpressions;

namespace Parity;

public sealed record CheckResult(List<Finding> Failures, List<Finding> Warnings, List<Row> Rows, int Exceptions);

public static class Checker
{
    public static CheckResult Run(Repo repo, List<Row> fresh, Dictionary<string, List<string>> members)
    {
        var fail = new List<Finding>();
        var warn = new List<Finding>();
        var rows = Ledger.Read(repo);
        void Fail(string code, Row r, string message) => fail.Add(new(code, Repo.LedgerDir + r.Group + ".csv", 0, r.Id + ": " + message));

        // The original's build must be readable, or the inventory would silently shrink.
        foreach (string f in repo.MissingLegacyFiles)
            fail.Add(new("P01", f, 0, "listed in the original project but not found"));

        // Drift between the original source and the ledger.
        var ledgerIds = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Count());
        var freshIds = fresh.ToDictionary(r => r.Id);
        foreach (Row r in fresh.Where(r => !ledgerIds.ContainsKey(r.Id)))
            Fail("D01", r, "exists in the original but is missing from the ledger; run 'parity inventory'");
        foreach (Row r in rows.Where(r => !freshIds.ContainsKey(r.Id)))
            Fail("D02", r, "is in the ledger but no longer in the original; run 'parity inventory'");
        foreach (var d in ledgerIds.Where(x => x.Value > 1))
            Fail("D03", rows.First(r => r.Id == d.Key), "appears " + d.Value + " times in the ledger");

        // Every item belongs to a milestone.
        var rules = Milestones.Read(repo);
        foreach (var rule in rules.Where(r => !Milestones.Names.Contains(r.Milestone) || r.Match.Trim('*', ':') is "" or "group" or "file" || r.Area == ""))
            fail.Add(new("M02", Repo.MilestoneFile, 0, "bad rule: " + rule.Milestone + "," + rule.Match + " (unknown milestone, catch-all pattern or no area)"));
        foreach (Row r in fresh.Where(r => Milestones.Find(rules, r) == null))
            Fail("M01", r, "is not assigned to a milestone in " + Repo.MilestoneFile);
        foreach (var rule in rules.Where(rule => !fresh.Any(r => ReferenceEquals(Milestones.Find(rules, r), rule))))
            warn.Add(new("M03", Repo.MilestoneFile, 0, "rule matches nothing: " + rule.Match));

        // Claims made in the ledger.
        var code = NewCode.Read(repo);
        var open = rows.Where(r => r.Status is "todo" or "partial" or "blocked").Select(r => r.Id).ToHashSet();
        // Projects with views; an engine class alone does not give the user a button.
        var windowProjects = repo.Files.Keys.Where(f => f.StartsWith("src/") && f.EndsWith("axaml")).Select(f => string.Join('/', f.Split('/').Take(2)) + "/").ToHashSet();
        foreach (Row r in rows)
        {
            if (!Row.Statuses.Contains(r.Status)) { Fail("D04", r, "unknown status '" + r.Status + "'"); continue; }
            if (r.Status is "done" or "partial")
            {
                var impls = new List<NewCode.Symbol>();
                if (r.Impl == "") Fail(r.Status == "done" ? "S01" : "S10", r, r.Status + " without an impl");
                foreach (string impl in Split(r.Impl))
                {
                    var (error, message, hits) = code.Verify(impl);
                    if (error != null) Fail(error, r, message);
                    else impls.AddRange(hits);
                }
                if (r.Status == "done")
                {
                    Tests(code, r, impls, Fail);
                    if (r.Kind is "form" or "action" or "control" && impls.Count > 0 && !impls.Any(s => !s.Linked && windowProjects.Any(s.File.StartsWith)))
                        Fail("S19", r, "is part of a window, but no impl is in a project with windows");
                    // Linked legacy code follows the original by itself; everything else has to be looked at again.
                    string current = freshIds.TryGetValue(r.Id, out Row? now) ? now.Hash : r.Hash;
                    if (impls.Any(s => !s.Linked) && r.Verified != current)
                        Fail("S09", r, r.Verified == "" ? "done without a verified hash; use 'parity set'" : "the original changed since this was verified; compare again, then use 'parity set'");
                }
            }
            if (r.Status == "partial" && r.Notes.Length < 15) Fail("S11", r, "partial needs a note saying exactly what is missing");
            if (r.Status == "blocked" && r.Notes.Length < 15) Fail("S12", r, "blocked needs a reason in notes");
            if (r.Status == "dropped" && (r.ApprovedBy == "" || r.Notes.Length < 15)) Fail("S13", r, "dropped needs approved_by and a reason in notes");
            if (r.Kind == "engine" && r.Status == "done" && r.Impl != "" && members.TryGetValue(r.Id[7..], out var original))
            {
                var missing = code.MissingMembers(r.Id[7..], original);
                if (missing.Count > 0) Fail("S17", r, "done, but the new code lacks " + missing.Count + " members of the original: " + string.Join(", ", missing.Take(8)) + (missing.Count > 8 ? ", ..." : ""));
            }
            if (r.Kind == "form" && r.Status == "done" && !r.Id.Contains("()/dialog"))
            {
                var left = rows.Where(x => x.Form == r.Form && x.Kind is "action" or "control" or "method" && open.Contains(x.Id)).ToList();
                if (left.Count > 0) Fail("S15", r, "form is done but " + left.Count + " of its items are open, e.g. " + left[0].Id);
            }
        }
        foreach (var (id, file, line) in code.TraitUses.Where(t => !freshIds.ContainsKey(t.id)))
            fail.Add(new("S14", file, line, "test refers to unknown parity id '" + id + "'"));
        foreach (var t in code.Tests.Where(t => t.Traits.Count > 15))
            warn.Add(new("S16", t.File, NewCode.Line(t.Node), t.Name + " claims " + t.Traits.Count + " items; check that it really exercises them"));

        // Stubs in the new code, minus exceptions that were written down with a reason.
        var allowed = repo.Files.TryGetValue(Repo.AllowFile, out string? text) ? Csv.ParseTable(text) : new();
        var used = new HashSet<Dictionary<string, string>>();
        int exceptions = 0;
        foreach (Finding f in StubScanner.Scan(repo, code).Concat(StubScanner.ScanShared(repo, code)))
        {
            var hit = allowed.FirstOrDefault(a => a["file"] == f.File && a["code"] == f.Code && a["contains"].Length >= 5 && f.Snippet.Contains(a["contains"]) && a["reason"].Length >= 15);
            if (hit == null) fail.Add(f);
            else { used.Add(hit); exceptions++; }
        }
        foreach (var a in allowed.Where(a => !used.Contains(a)))
            fail.Add(new("C08", Repo.AllowFile, 0, "exception is unused or incomplete (needs file, code, contains, reason): " + a["file"] + " " + a["code"]));
        // An exception for work that is still to come names the item, and ends when that item is finished.
        foreach (var a in allowed.Where(a => a.GetValueOrDefault("item", "") != ""))
            if (!open.Contains(a["item"]))
                fail.Add(new("C08", Repo.AllowFile, 0, "exception waits for '" + a["item"] + "', which is " + (ledgerIds.ContainsKey(a["item"]) ? "no longer open" : "not in the ledger") + ": " + a["file"] + " " + a["code"]));
        return new(fail, warn, rows, exceptions);
    }

    private static void Tests(NewCode code, Row r, List<NewCode.Symbol> impls, Action<string, Row, string> fail)
    {
        if (r.Test == "") { fail("S04", r, "done without a test"); return; }
        foreach (string name in Split(r.Test))
        {
            var t = code.FindTest(name);
            if (t == null) { fail("S05", r, "test '" + name + "' does not exist in tests/"); continue; }
            if (!t.Traits.Contains(r.Id)) fail("S06", r, "test '" + name + "' is not marked [Trait(\"Parity\", \"" + r.Id + "\")]");
            if (!t.IsTest || t.Skipped) fail("S07", r, "test '" + name + "' is skipped or is not a test");
            if (!t.Asserts) fail("S08", r, "test '" + name + "' does not assert anything");
            // Code can be reached without naming it, but then somebody has to say how.
            if (impls.Count > 0 && !impls.Any(s => t.Mentions.Contains(s.Name) || t.Mentions.Contains(Simple(s.Type))) && !Regex.IsMatch(r.Notes, @"\bTest: .{15}"))
                fail("S18", r, "test '" + name + "' does not mention " + string.Join(" or ", Split(r.Impl)) + "; if it does reach that code, write how in the notes: \"Test: ...\"");
        }
    }

    private static string Simple(string type) => Regex.Replace(type, @"^.*\.|`.*$", "");

    private static IEnumerable<string> Split(string s) => s.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
