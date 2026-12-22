using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
        foreach (Row r in rows)
        {
            if (!Row.Statuses.Contains(r.Status)) { Fail("D04", r, "unknown status '" + r.Status + "'"); continue; }
            if (r.Status is "done" or "partial")
            {
                bool linked = true;
                if (r.Impl == "") Fail(r.Status == "done" ? "S01" : "S10", r, r.Status + " without an impl");
                foreach (string impl in Split(r.Impl))
                {
                    var (error, message, isLinked) = code.Verify(impl);
                    if (error != null) Fail(error, r, message);
                    linked &= isLinked;
                }
                if (r.Status == "done")
                {
                    Tests(code, r, Fail);
                    // Linked legacy code follows the original by itself; everything else has to be looked at again.
                    string current = freshIds.TryGetValue(r.Id, out Row? now) ? now.Hash : r.Hash;
                    if (!linked && r.Verified != current)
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
                var left = rows.Where(x => x.Form == r.Form && x.Kind is "action" or "control" or "method" && x.Form == r.Form && open.Contains(x.Id)).ToList();
                if (left.Count > 0) Fail("S15", r, "form is done but " + left.Count + " of its items are open, e.g. " + left[0].Id);
            }
        }
        foreach (var (id, file, line) in code.TraitUses.Where(t => !freshIds.ContainsKey(t.id)))
            fail.Add(new("S14", file, line, "test refers to unknown parity id '" + id + "'"));
        foreach (var t in code.Tests.Where(t => t.Traits.Count > 15))
            warn.Add(new("S16", t.File, NewCode.Line(t.Node), t.Name + " claims " + t.Traits.Count + " items; check that it really exercises them"));

        // New branches written inside shared legacy files. The files themselves are not scanned, so point these out.
        foreach (var (file, root) in code.LinkedTrees)
        {
            static bool GivesUp(IdentifierNameSyntax i) => i.Identifier.Text is "PlatformNotSupportedException" or "NotImplementedException";
            // What the original never implemented either is not a loss: only report code that exists in the new build alone.
            var before = CSharpSyntaxTree.ParseText(repo.Files[file], path: file).GetCompilationUnitRoot()
                .DescendantNodes().OfType<IdentifierNameSyntax>().Where(GivesUp).Select(i => i.SpanStart).ToHashSet();
            foreach (var t in root.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => GivesUp(i) && !before.Contains(i.SpanStart)))
                warn.Add(new("X01", file, NewCode.Line(t), "shared file gives up with " + t.Identifier.Text + " in the new build; the items behind it are not done"));
        }

        // Stubs in the new code, minus exceptions that were written down with a reason.
        var allowed = repo.Files.TryGetValue(Repo.AllowFile, out string? text) ? Csv.ParseTable(text) : new();
        var used = new HashSet<Dictionary<string, string>>();
        int exceptions = 0;
        foreach (Finding f in StubScanner.Scan(repo, code))
        {
            var hit = allowed.FirstOrDefault(a => a["file"] == f.File && a["code"] == f.Code && a["contains"].Length >= 5 && f.Snippet.Contains(a["contains"]) && a["reason"].Length >= 15);
            if (hit == null) fail.Add(f);
            else { used.Add(hit); exceptions++; }
        }
        foreach (var a in allowed.Where(a => !used.Contains(a)))
            fail.Add(new("C08", Repo.AllowFile, 0, "exception is unused or incomplete (needs file, code, contains, reason): " + a["file"] + " " + a["code"]));
        return new(fail, warn, rows, exceptions);
    }

    private static void Tests(NewCode code, Row r, Action<string, Row, string> fail)
    {
        if (r.Test == "") { fail("S04", r, "done without a test"); return; }
        foreach (string name in Split(r.Test))
        {
            var t = code.FindTest(name);
            if (t == null) { fail("S05", r, "test '" + name + "' does not exist in tests/"); continue; }
            if (!t.Traits.Contains(r.Id)) fail("S06", r, "test '" + name + "' is not marked [Trait(\"Parity\", \"" + r.Id + "\")]");
            if (!t.IsTest || t.Skipped) fail("S07", r, "test '" + name + "' is skipped or is not a test");
            if (!t.Asserts) fail("S08", r, "test '" + name + "' does not assert anything");
        }
    }

    private static IEnumerable<string> Split(string s) => s.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
