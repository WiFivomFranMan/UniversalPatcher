using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Parity;

public sealed record Finding(string Code, string File, int Line, string Message, string Snippet = "")
{
    public override string ToString() => Code + "  " + File + (Line > 0 ? ":" + Line : "") + "  " + Message;
}

/// <summary>Looks for unfinished work in src/, and in shared files from Source/ for what only the new build contains.</summary>
public static class StubScanner
{
    private static readonly Regex Marker = new(
        @"\b(TODO|FIXME|HACK|XXX)\b|(?i:\bstub(s|bed)?\b|\bplaceholder\b|\bcoming soon\b|\bunimplemented\b|\bnot\s+(yet\s+)?(implemented|ported|wired|supported yet|available yet)\b|\bto be implemented\b)",
        RegexOptions.CultureInvariant);
    /// <summary>Methods whose job is to pass on a message.</summary>
    private static readonly Regex MessageHelper = new("^(Log|Show|Tell|Say|Warn|Report|Notify|Alert|Append|Print|Write)");
    private static readonly HashSet<string> CommandControls = new()
    {
        "Button", "RepeatButton", "ToggleButton", "SplitButton", "ToggleSplitButton", "DropDownButton", "HyperlinkButton", "MenuItem", "NativeMenuItem"
    };
    private static readonly string[] Triggers =
        { "Command", "Click", "Tapped", "IsCheckedChanged", "IsChecked", "ItemsSource", "Flyout", "NavigateUri", "PointerPressed", "Menu" };

    public static List<Finding> Scan(Repo repo, NewCode code)
    {
        var findings = new List<Finding>();
        var axamlHandlers = new HashSet<string>();
        string allCode = string.Join('\n', code.SourceTrees.Select(t => t.root.ToString()));
        foreach (var (file, text) in repo.Files.Where(f => f.Key.StartsWith("src/") && Regex.IsMatch(f.Key, @"\.a?xaml$")))
            Axaml(file, text, allCode, findings, axamlHandlers);
        foreach (var (file, root) in code.SourceTrees)
            CSharp(file, root, axamlHandlers, findings);
        return findings.Distinct().OrderBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ThenBy(f => f.Code, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The shared files belong to the original, so what it does or leaves unfinished itself is not reported. They are read twice, as the
    /// original compiles them and as the new build does, and only what the new build adds or loses is a finding.
    /// </summary>
    public static List<Finding> ScanShared(Repo repo, NewCode code)
    {
        var result = new List<Finding>();
        foreach (var (file, after) in code.LinkedTrees)
        {
            var before = CSharpSyntaxTree.ParseText(repo.Files[file], new CSharpParseOptions(LanguageVersion.Latest,
                preprocessorSymbols: repo.NewSymbols.Where(repo.LegacySymbols.Contains)), file).GetCompilationUnitRoot();
            List<Finding> Find(CompilationUnitSyntax root)
            {
                var found = new List<Finding>();
                CSharp(file, root, new(), found, shared: true);
                return found;
            }
            var known = Find(before).Select(f => (f.Code, f.Line, f.Message)).ToHashSet();
            var hits = Find(after).Where(f => !known.Contains((f.Code, f.Line, f.Message))).ToList();
            hits.AddRange(Lost(file, before, after));
            // One gap, one finding: a method is not reported on top of the lines inside it.
            hits.RemoveAll(f => after.DescendantNodes().OfType<BaseMethodDeclarationSyntax>().Any(m => NewCode.Line(m) == f.Line
                && hits.Any(x => x.Line > f.Line && x.Line <= m.GetLocation().GetLineSpan().EndLinePosition.Line + 1)));
            foreach (var f in hits.GroupBy(f => f.Line).Select(g => g.First()))
                result.Add(f with { Code = "X01", Message = "only in the new build: " + f.Message });
        }
        return result.OrderBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ToList();
    }

    /// <summary>Work the original does in a method and the new build does not: a body reduced to nothing, or lines left out without a replacement.</summary>
    private static IEnumerable<Finding> Lost(string file, CompilationUnitSyntax before, CompilationUnitSyntax after)
    {
        string[] lines = after.ToFullString().Split('\n');
        Finding At(int line, string message) => new("X01", file, line, message, lines[line - 1].Trim());
        // The text is the same in both readings, so a method starts at the same position.
        var originals = before.DescendantNodes().OfType<BaseMethodDeclarationSyntax>().ToDictionary(m => m.SpanStart);
        foreach (var m in after.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
        {
            if (!originals.TryGetValue(m.SpanStart, out var o)) continue;
            static bool Idle(BaseMethodDeclarationSyntax x) => Bodies.IsInert(x.Body, x.ExpressionBody?.Expression)
                || (x.Body is { Statements.Count: 1 } b && b.Statements[0] is ReturnStatementSyntax { Expression: IdentifierNameSyntax });
            if (Idle(m) && !Idle(o))
                yield return At(NewCode.Line(m), "this method does no work, the original's does");
        }
        foreach (var d in after.DescendantTrivia(descendIntoTrivia: true).Select(t => t.GetStructure()).OfType<IfDirectiveTriviaSyntax>())
        {
            var branches = d.GetRelatedDirectives().OfType<BranchingDirectiveTriviaSyntax>().ToList();
            if (branches.Any(b => b.BranchTaken) || d.ParentTrivia.Token.Parent?.AncestorsAndSelf().Any(n => n is BlockSyntax or SwitchStatementSyntax) != true) continue;
            // Lines the original leaves out as well are not lost.
            var same = before.FindTrivia(d.SpanStart).GetStructure() as IfDirectiveTriviaSyntax;
            if (same?.GetRelatedDirectives().OfType<BranchingDirectiveTriviaSyntax>().Any(b => b.BranchTaken) == true)
                yield return At(NewCode.Line(d), "lines of the original are left out here without a replacement");
        }
    }

    private static void CSharp(string file, CompilationUnitSyntax root, HashSet<string> axamlHandlers, List<Finding> findings, bool shared = false)
    {
        string[] lines = root.ToFullString().Split('\n');
        void Add(string code, int line, string message) => findings.Add(new(code, file, line, message, line <= lines.Length ? lines[line - 1].Trim() : ""));
        int LineAt(int position) => root.SyntaxTree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0)).StartLinePosition.Line + 1;

        foreach (var id in root.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.Text == "NotImplementedException"))
            Add("C01", NewCode.Line(id), "NotImplementedException");

        foreach (var id in root.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.Text == "PlatformNotSupportedException"))
            Add("C10", NewCode.Line(id), "gives up on some platforms; needs an exception with a reason");

        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: false).Where(t => t.ToString().Length > 0 && !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia)
            && !(shared && t.IsKind(SyntaxKind.DisabledTextTrivia))))
            foreach (Match m in Marker.Matches(trivia.ToFullString()))
                Add("C02", LineAt(trivia.FullSpan.Start + m.Index), "unfinished-work marker '" + m.Value + "'");
        foreach (var tok in root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken) || t.IsKind(SyntaxKind.MultiLineRawStringLiteralToken) || t.IsKind(SyntaxKind.SingleLineRawStringLiteralToken)))
            if (Marker.Match(tok.ValueText) is { Success: true } m)
                Add("C02", LineAt(tok.SpanStart), "text says '" + m.Value + "'");
        foreach (var node in root.DescendantNodes())
        {
            string name = node switch { MethodDeclarationSyntax m => m.Identifier.Text, BaseTypeDeclarationSyntax t => t.Identifier.Text, _ => "" };
            if (Regex.IsMatch(name, @"^Stub(?![a-z])|(?<=[a-z0-9])Stub$|^Stub$"))
                Add("C02", NewCode.Line(node), "named as a stub: " + name);
        }

        var commandMethods = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Where(o => Names.Last(o.Type).EndsWith("Command")).SelectMany(o => o.ArgumentList?.Arguments.Select(a => a.Expression) ?? [])
            .Concat(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => i.Expression.ToString().StartsWith("ReactiveCommand.")).SelectMany(i => i.ArgumentList.Arguments.Select(a => a.Expression)))
            .Concat(root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(a => a.IsKind(SyntaxKind.AddAssignmentExpression)).Select(a => a.Right)).ToList();
        var names = commandMethods.OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text).Concat(axamlHandlers).ToHashSet();

        foreach (var m in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (m.Body == null && m.ExpressionBody == null) continue;
            bool command = m.AttributeLists.SelectMany(a => a.Attributes).Any(a => Names.Last(a.Name).StartsWith("RelayCommand")) || names.Contains(m.Identifier.Text)
                || (m.ParameterList.Parameters.Count == 2 && m.ParameterList.Parameters[1].Type?.ToString().TrimEnd('?').EndsWith("EventArgs") == true);
            if (command && Bodies.IsMessageOnly(m.Body, m.ExpressionBody?.Expression))
                Add("C04", NewCode.Line(m), "command or handler '" + m.Identifier.Text + "' only shows a message");
            else if (command && Bodies.IsInert(m.Body, m.ExpressionBody?.Expression))
                Add("C03", NewCode.Line(m), "command or handler '" + m.Identifier.Text + "' does nothing");
            else if (m.Body is { Statements.Count: 0 })
                Add("C09", NewCode.Line(m), "method '" + m.Identifier.Text + "' is empty");
            else if (!MessageHelper.IsMatch(m.Identifier.Text) && Bodies.IsInert(m.Body, m.ExpressionBody?.Expression))
                Add("C11", NewCode.Line(m), "method '" + m.Identifier.Text + "' " + (Bodies.IsMessageOnly(m.Body, m.ExpressionBody?.Expression) ? "only shows a message"
                    : Bodies.GivesUp(m.Body, m.ExpressionBody?.Expression) ? "only gives up" : "returns the same value every time"));
        }
        foreach (var p in root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Where(p => p.ExpressionBody?.Expression.IsKind(SyntaxKind.FalseLiteralExpression) == true))
            Add("C11", NewCode.Line(p), "property '" + p.Identifier.Text + "' is always false");
        foreach (var list in root.DescendantNodes().Select(n => n switch { BlockSyntax b => b.Statements, SwitchSectionSyntax s => s.Statements, _ => default }).Where(l => l.Count > 1))
            for (int i = 0; i < list.Count - 1; i++)
                if (list[i] is ReturnStatementSyntax or ThrowStatementSyntax && list.Skip(i + 1).Any(x => x is not (LocalFunctionStatementSyntax or LabeledStatementSyntax or BreakStatementSyntax or EmptyStatementSyntax)))
                {
                    Add("C12", NewCode.Line(list[i]), "the code after this never runs");
                    break;
                }
        foreach (var lambda in commandMethods.OfType<AnonymousFunctionExpressionSyntax>())
        {
            if (Bodies.IsMessageOnly(lambda.Block, lambda.ExpressionBody))
                Add("C04", NewCode.Line(lambda), "command or handler only shows a message");
            else if (Bodies.IsInert(lambda.Block, lambda.ExpressionBody))
                Add("C03", NewCode.Line(lambda), "command or handler does nothing");
        }
        foreach (var c in root.DescendantNodes().OfType<CatchClauseSyntax>())
        {
            string type = c.Declaration == null ? "" : Names.Last(c.Declaration.Type);
            if (c.Block.Statements.Count == 0)
            {
                if (type is not ("OperationCanceledException" or "TaskCanceledException")) Add("C05", NewCode.Line(c), "empty catch block hides errors");
            }
            // Expecting one particular error and answering it with a value is fine; doing that for every error is not.
            else if (type is "" or "Exception" && c.Filter == null && c.Block.Statements.All(Bodies.IsSilentExit))
                Add("C05", NewCode.Line(c), "catch block leaves without reporting the error");
        }
    }

    private static void Axaml(string file, string text, string allCode, List<Finding> findings, HashSet<string> handlers)
    {
        XDocument doc;
        try { doc = XDocument.Parse(text, LoadOptions.SetLineInfo); }
        catch (XmlException ex) { findings.Add(new("C02", file, ex.LineNumber, "not valid XML: " + ex.Message)); return; }
        static int Line(XObject o) => ((IXmlLineInfo)o).LineNumber;

        foreach (var c in doc.DescendantNodes().OfType<XComment>())
            if (Marker.Match(c.Value) is { Success: true } m) findings.Add(new("C02", file, Line(c), "unfinished-work marker '" + m.Value + "'", c.Value.Trim()));
        foreach (var e in doc.Descendants())
        {
            foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration))
            {
                if (Marker.Match(a.Value) is { Success: true } m)
                    findings.Add(new("C02", file, Line(a), a.Name.LocalName + " says '" + m.Value + "'", a.Value));
                if (Regex.IsMatch(a.Value, @"^[A-Za-z_]\w*$") && a.Name.LocalName is "Click" or "Tapped" or "DoubleTapped" or "SelectionChanged" or "IsCheckedChanged" or "PointerPressed" or "TextChanged" or "ValueChanged" or "Loaded")
                    handlers.Add(a.Value);
            }
            if (e.Nodes().OfType<XText>().FirstOrDefault(t => Marker.IsMatch(t.Value)) is { } inner)
                findings.Add(new("C02", file, Line(e), "text says '" + Marker.Match(inner.Value).Value + "'", inner.Value.Trim()));

            string type = e.Name.LocalName;
            if (!CommandControls.Contains(type)) continue;
            string? Attr(string n) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == n)?.Value;
            string caption = Attr("Header") ?? Attr("Content") ?? Attr("Name") ?? "";
            if (type.EndsWith("MenuItem") && caption == "-") continue;
            string? name = Attr("Name");
            bool wired = Triggers.Any(t => Attr(t) != null || e.Elements().Any(x => x.Name.LocalName == type + "." + t))
                || (type.EndsWith("MenuItem") && e.Descendants().Any(x => x.Name.LocalName == type))
                || (name != null && Regex.IsMatch(allCode, @"\b" + Regex.Escape(name) + @"\s*\.\s*(Click\s*\+=|Command\s*=|IsCheckedChanged\s*\+=|ItemsSource\s*=)"));
            if (!wired)
                findings.Add(new("C06", file, Line(e), type + " '" + caption + "' has no command or handler", caption));
            if (Attr("IsEnabled") is "False" or "false" || Attr("IsVisible") is "False" or "false")
                findings.Add(new("C07", file, Line(e), type + " '" + caption + "' is permanently disabled or hidden", caption));
        }
    }
}
