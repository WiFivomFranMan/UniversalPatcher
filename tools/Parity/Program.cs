using System.Text;
using Parity;

Console.OutputEncoding = Encoding.UTF8;
var argList = args.ToList();
string? Option(string name)
{
    int i = argList.IndexOf(name);
    if (i < 0 || i + 1 >= argList.Count) return null;
    string v = argList[i + 1];
    argList.RemoveRange(i, 2);
    return v;
}

try
{
    string? rootArg = Option("--root");
    string command = argList.FirstOrDefault() ?? "help";
    if (command == "selftest")
        return SelfTest.Run();
    if (command is not ("inventory" or "check" or "report" or "list" or "set"))
    {
        Console.WriteLine("""
            parity - keeps the port complete

              parity inventory                 rebuild the ledger from the original source (recorded work is kept)
              parity check                     fail if anything is missing, unassigned, stubbed or wrongly marked done
              parity report                    write docs/port/STATUS.md
              parity list [--milestone M1] [--form FrmTuner] [--kind action] [--status todo]
              parity set <id> <status> [--impl A.B;C.D] [--test Class.Method] [--note text] [--approved-by who]
              parity selftest                  prove that every rule catches what it should

            Add --root <folder> when not running inside the repository.
            """);
        return command == "help" ? 0 : 2;
    }

    string root = rootArg ?? Repo.FindRoot();
    var repo = Repo.Load(root);
    void Write(string rel, string text)
    {
        string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text, new UTF8Encoding(false));
    }

    switch (command)
    {
        case "inventory":
        {
            var (rows, info) = Inventory.Build(repo);
            var (files, added, gone, changed) = Ledger.Merge(repo, rows);
            foreach (string stale in repo.Files.Keys.Where(k => k.StartsWith(Repo.LedgerDir) && !files.ContainsKey(k)))
                File.Delete(Path.Combine(root, stale.Replace('/', Path.DirectorySeparatorChar)));
            foreach (var (path, text) in files)
                Write(path, text);
            foreach (string kind in Ledger.Kinds)
                Console.WriteLine($"{rows.Count(r => r.Kind == kind),6}  {kind}");
            Console.WriteLine($"{rows.Count,6}  total, {rows.Count(r => Ledger.UserFacing.Contains(r.Kind))} user-facing; {info.EnumCount} enums not listed separately");
            Console.WriteLine($"added {added.Count}, moved to _removed.csv {gone.Count}, original changed under recorded work {changed.Count}");
            foreach (Row r in gone) Console.WriteLine("  gone:    " + r.Id);
            foreach (Row r in changed) Console.WriteLine("  changed: " + r.Id);
            foreach (string f in repo.UncompiledLegacyFiles) Console.WriteLine("  not part of the original build: " + f);
            foreach (string w in info.Warnings.Distinct().OrderBy(x => x, StringComparer.Ordinal)) Console.WriteLine("  warning: " + w);
            var (undocumented, unhandled) = Inventory.CompareScriptDocs(repo, rows);
            Console.WriteLine("  script commands not in Script_Commands.txt: " + string.Join(", ", undocumented));
            Console.WriteLine("  script commands documented but not handled: " + (unhandled.Count == 0 ? "none" : string.Join(", ", unhandled)));
            return 0;
        }
        case "check":
        {
            var (rows, info) = Inventory.Build(repo);
            var result = Checker.Run(repo, rows, info.Members);
            foreach (var g in result.Failures.GroupBy(f => f.Code).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                foreach (Finding f in g.Take(50)) Console.WriteLine(f);
                if (g.Count() > 50) Console.WriteLine($"{g.Key}  ... and {g.Count() - 50} more");
            }
            foreach (Finding w in result.Warnings) Console.WriteLine("warning " + w);
            Console.WriteLine($"{result.Rows.Count} items, {result.Rows.Count(r => r.Status == "done")} done, {result.Failures.Count} failures, {result.Warnings.Count} warnings");
            return result.Failures.Count == 0 ? 0 : 1;
        }
        case "report":
        {
            var (rows, info) = Inventory.Build(repo);
            var result = Checker.Run(repo, rows, info.Members);
            Write("docs/port/STATUS.md", Report.Status(result.Rows, Milestones.Read(repo), result.Exceptions));
            Console.WriteLine("wrote docs/port/STATUS.md" + (result.Failures.Count > 0 ? $" (note: 'parity check' reports {result.Failures.Count} failures)" : ""));
            return 0;
        }
        case "list":
        {
            string? milestone = Option("--milestone"), form = Option("--form"), kind = Option("--kind"), status = Option("--status");
            var rules = Milestones.Read(repo);
            var hits = Ledger.Read(repo).Where(r => (form == null || r.Form.Equals(form, StringComparison.OrdinalIgnoreCase)) && (kind == null || r.Kind == kind) && (status == null || r.Status == status)
                && (milestone == null || Milestones.Find(rules, r)?.Milestone == milestone)).OrderBy(r => Ledger.KindOrder(r.Kind)).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
            foreach (Row r in hits)
                Console.WriteLine($"{r.Status,-8}{r.Id}  \"{(r.Path != "" ? r.Path + " | " : "") + r.Text}\"  {r.Legacy}{(r.Lines != "" ? " (" + r.Lines + " lines)" : "")}");
            Console.WriteLine(hits.Count + " items");
            return 0;
        }
        case "set":
        {
            string? impl = Option("--impl"), test = Option("--test"), note = Option("--note"), by = Option("--approved-by");
            if (argList.Count != 3 || !Row.Statuses.Contains(argList[2]))
                throw new ArgumentException("usage: parity set <id> <" + string.Join('|', Row.Statuses) + "> [--impl ..] [--test ..] [--note ..] [--approved-by ..]");
            var all = Ledger.Read(repo);
            Row row = all.FirstOrDefault(r => r.Id == argList[1]) ?? throw new ArgumentException("no ledger item with id " + argList[1]);
            row.Status = argList[2];
            row.Impl = impl ?? row.Impl; row.Test = test ?? row.Test; row.Notes = note ?? row.Notes; row.ApprovedBy = by ?? row.ApprovedBy;
            row.Verified = row.Status == "done" ? row.Hash : "";
            Write(Repo.LedgerDir + row.Group + ".csv", Ledger.Render(all.Where(r => r.Group == row.Group)));
            Console.WriteLine(row.Status + "  " + row.Id);
            return 0;
        }
    }
    return 2;
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 2;
}
