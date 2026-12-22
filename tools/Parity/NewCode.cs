using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Parity;

/// <summary>Index of the new code (src/) and its tests (tests/), used to verify claims made in the ledger.</summary>
public sealed class NewCode
{
    public sealed record Symbol(string Type, string Name, SyntaxNode Node, string File, bool Linked);
    public sealed record TestMethod(string Type, string Name, MethodDeclarationSyntax Node, string File, HashSet<string> Traits, bool IsTest, bool Skipped, bool Asserts);

    public List<Symbol> Symbols { get; } = new();
    public List<TestMethod> Tests { get; } = new();
    public List<(string file, CompilationUnitSyntax root)> SourceTrees { get; } = new();
    public List<(string file, CompilationUnitSyntax root)> LinkedTrees { get; } = new();
    public List<(string id, string file, int line)> TraitUses { get; } = new();

    public static NewCode Read(Repo repo)
    {
        var code = new NewCode();
        var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: repo.NewSymbols);
        foreach (var (file, text) in repo.Files.Where(f => f.Key.StartsWith("src/") && f.Key.EndsWith(".cs")))
        {
            var root = CSharpSyntaxTree.ParseText(text, options, file).GetCompilationUnitRoot();
            code.SourceTrees.Add((file, root));
            code.Index(root, file, false);
        }
        foreach (string file in repo.LinkedLegacyFiles)
        {
            var root = CSharpSyntaxTree.ParseText(repo.Files[file], options, file).GetCompilationUnitRoot();
            code.LinkedTrees.Add((file, root));
            code.Index(root, file, true);
        }

        var tests = repo.Files.Where(f => f.Key.StartsWith("tests/") && f.Key.EndsWith(".cs"))
            .Select(f => (file: f.Key, root: CSharpSyntaxTree.ParseText(f.Value, path: f.Key).GetCompilationUnitRoot())).ToList();
        var helpers = tests.SelectMany(t => t.root.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToLookup(m => m.Identifier.Text);
        foreach (var (file, root) in tests)
        {
            foreach (var m in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var type = m.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
                if (type == null) continue;
                var facts = m.AttributeLists.SelectMany(l => l.Attributes).Where(a => Regex.IsMatch(Names.Last(a.Name), "(Fact|Theory)(Attribute)?$")).ToList();
                bool skipped = facts.Any(a => a.ArgumentList?.Arguments.Any(x => x.NameEquals?.Name.Identifier.Text == "Skip") == true)
                    || m.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => Regex.IsMatch(i.Expression.ToString(), @"^Assert\.Skip$"));
                code.Tests.Add(new TestMethod(Names.Qualified(type), m.Identifier.Text, m, file,
                    code.Traits(m.AttributeLists, file).Concat(code.Traits(type.AttributeLists, file)).ToHashSet(),
                    facts.Count > 0, skipped, Asserts(m, helpers, new HashSet<MethodDeclarationSyntax>())));
            }
        }
        return code;
    }

    private IEnumerable<string> Traits(SyntaxList<AttributeListSyntax> lists, string file)
    {
        foreach (var a in lists.SelectMany(l => l.Attributes).Where(a => Names.Last(a.Name) is "Trait" or "TraitAttribute"))
        {
            var args = a.ArgumentList?.Arguments;
            if (args is not { Count: 2 } || UiModel.Constant(args.Value[0].Expression) != "Parity" || UiModel.Constant(args.Value[1].Expression) is not { } id)
                continue;
            TraitUses.Add((id, file, Line(a)));
            yield return id;
        }
    }

    private void Index(CompilationUnitSyntax root, string file, bool linked)
    {
        foreach (var t in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            string q = Names.Qualified(t);
            Symbols.Add(new Symbol(q, "", t, file, linked));
            if (t is not TypeDeclarationSyntax type) continue;
            foreach (var m in type.Members)
            {
                switch (m)
                {
                    case MethodDeclarationSyntax x: Symbols.Add(new(q, x.Identifier.Text, x, file, linked)); break;
                    case ConstructorDeclarationSyntax x: Symbols.Add(new(q, x.Identifier.Text, x, file, linked)); break;
                    case PropertyDeclarationSyntax x: Symbols.Add(new(q, x.Identifier.Text, x, file, linked)); break;
                    case FieldDeclarationSyntax x:
                        foreach (var v in x.Declaration.Variables) Symbols.Add(new(q, v.Identifier.Text, x, file, linked));
                        break;
                }
            }
        }
    }

    /// <summary>Finds "Type", "Type.Member" or "Namespace.Type.Member". Returns an error text when it is missing, ambiguous or a stub.</summary>
    public (string? code, string message, bool linked) Verify(string impl)
    {
        string name = impl.Contains('(') ? impl[..impl.IndexOf('(')] : impl.Trim();
        var hits = Symbols.Where(s => Matches(s.Type + (s.Name == "" ? "" : "." + s.Name), name)).ToList();
        if (hits.Count == 0)
            return ("S02", "impl '" + impl + "' does not exist in src/", false);
        if (hits.Select(h => h.Type).Distinct().Count() > 1)
            return ("S02", "impl '" + impl + "' is ambiguous (" + string.Join(", ", hits.Select(h => h.Type).Distinct()) + "); add the namespace", false);
        if (!hits.Any(h => IsReal(h.Node)))
            return ("S03", "impl '" + impl + "' has no real body", false);
        return (null, "", hits.All(h => h.Linked));
    }

    /// <summary>Methods and properties of an original class that the new code does not have, e.g. because "#if" leaves them out.</summary>
    public List<string> MissingMembers(string qualifiedType, IEnumerable<string> legacyMembers)
    {
        var have = Symbols.Where(s => s.Type == qualifiedType).Select(s => s.Name).ToHashSet();
        return have.Count == 0 ? new() : legacyMembers.Where(m => !have.Contains(m)).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
    }

    private static bool Matches(string full, string name) => full == name || full.EndsWith("." + name, StringComparison.Ordinal);

    private static bool IsReal(SyntaxNode n) => n switch
    {
        MethodDeclarationSyntax m => m.Body != null || m.ExpressionBody != null ? !Bodies.IsInert(m.Body, m.ExpressionBody?.Expression) : false,
        ConstructorDeclarationSyntax c => !Bodies.IsInert(c.Body, c.ExpressionBody?.Expression),
        PropertyDeclarationSyntax p => p.ExpressionBody != null ? !Bodies.IsInert(null, p.ExpressionBody.Expression)
            : p.AccessorList!.Accessors.All(a => a.Body == null && a.ExpressionBody == null) || p.AccessorList.Accessors.Any(a => !Bodies.IsInert(a.Body, a.ExpressionBody?.Expression)),
        FieldDeclarationSyntax => true,
        EnumDeclarationSyntax => true,
        TypeDeclarationSyntax t => t.ParameterListOrNull() != null || t.Members.Any(m => m is TypeDeclarationSyntax ? false : IsReal(m)),
        _ => false
    };

    private static bool Asserts(MethodDeclarationSyntax m, ILookup<string, MethodDeclarationSyntax> helpers, HashSet<MethodDeclarationSyntax> seen)
    {
        if (!seen.Add(m)) return false;
        foreach (var i in m.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            string text = i.Expression.ToString();
            if (Regex.IsMatch(text, @"^(Xunit\.)?Assert\.\w") && !text.EndsWith(".Skip"))
            {
                // Assert.True(true) and friends prove nothing.
                if (i.ArgumentList.Arguments.Count > 0 && i.ArgumentList.Arguments.All(a => a.Expression is LiteralExpressionSyntax)) continue;
                return true;
            }
            if (helpers[Names.Last(i.Expression)].Any(h => Asserts(h, helpers, seen)))
                return true;
        }
        return false;
    }

    public TestMethod? FindTest(string name)
    {
        name = name.Contains('(') ? name[..name.IndexOf('(')] : name.Trim();
        return Tests.FirstOrDefault(t => Matches(t.Type + "." + t.Name, name));
    }

    public static int Line(SyntaxNode n) => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}

public static class Bodies
{
    private static readonly Regex MessageCall = new(@"^(Logger|LoggerBold|Log\w*|WriteLine|Write|Show|Show\w*(Message|Info|Error|Warning|Dialog|Box|Toast)\w*|Alert\w*|Notify\w*|Toast\w*)$");

    public static ParameterListSyntax? ParameterListOrNull(this TypeDeclarationSyntax t) => (t as RecordDeclarationSyntax)?.ParameterList;

    /// <summary>True when the body does nothing: empty, throws "not implemented", returns a constant, or only shows a message.</summary>
    public static bool IsInert(BlockSyntax? block, ExpressionSyntax? expression)
    {
        if (expression != null) return InertExpression(expression);
        return block == null || block.Statements.All(InertStatement);
    }

    public static bool IsMessageOnly(BlockSyntax? block, ExpressionSyntax? expression) =>
        IsInert(block, expression) && (expression != null ? IsMessage(expression) : block!.DescendantNodes().OfType<ExpressionSyntax>().Any(IsMessage));

    private static bool InertStatement(StatementSyntax s) => s switch
    {
        EmptyStatementSyntax => true,
        ReturnStatementSyntax r => r.Expression == null || InertExpression(r.Expression),
        ThrowStatementSyntax t => t.Expression is ObjectCreationExpressionSyntax oc && Names.Last(oc.Type) is "NotImplementedException" or "NotSupportedException",
        ExpressionStatementSyntax e => InertExpression(e.Expression),
        BlockSyntax b => b.Statements.All(InertStatement),
        _ => false
    };

    private static bool InertExpression(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax p => InertExpression(p.Expression),
        AwaitExpressionSyntax a => InertExpression(a.Expression),
        ThrowExpressionSyntax t => t.Expression is ObjectCreationExpressionSyntax oc && Names.Last(oc.Type) is "NotImplementedException" or "NotSupportedException",
        LiteralExpressionSyntax or DefaultExpressionSyntax => true,
        PrefixUnaryExpressionSyntax u => InertExpression(u.Operand),
        MemberAccessExpressionSyntax m => m.ToString() is "Task.CompletedTask" or "string.Empty" or "String.Empty",
        InvocationExpressionSyntax i when i.Expression.ToString() is "Task.FromResult" => i.ArgumentList.Arguments.All(a => InertExpression(a.Expression)),
        InvocationExpressionSyntax => IsMessage(e),
        AssignmentExpressionSyntax a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Right is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression),
        _ => false
    };

    /// <summary>A message call whose text is not computed by the program (no calls inside its arguments).</summary>
    private static bool IsMessage(ExpressionSyntax e)
    {
        if (e is AwaitExpressionSyntax a) e = a.Expression;
        return e is InvocationExpressionSyntax i && MessageCall.IsMatch(Names.Last(i.Expression))
            && !i.ArgumentList.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(x => x.Expression.ToString() != "nameof")
            && !i.ArgumentList.DescendantNodes().OfType<AnonymousFunctionExpressionSyntax>().Any();
    }
}
