using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Parity;

/// <summary>Index of the new code (src/) and its tests (tests/), used to verify claims made in the ledger.</summary>
public sealed class NewCode
{
    public sealed record Symbol(string Type, string Name, SyntaxNode Node, string File, bool Linked);
    /// <param name="Mentions">Every name used in the test, in the helpers it calls and in the fields and constructors of its class.</param>
    public sealed record TestMethod(string Type, string Name, MethodDeclarationSyntax Node, string File, HashSet<string> Traits, bool IsTest, bool Skipped, bool Asserts, HashSet<string> Mentions);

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
        // Other tests are not helpers: a name they use says nothing about the test at hand.
        var ownTypes = tests.SelectMany(t => t.root.DescendantNodes().OfType<TypeDeclarationSyntax>()).Select(t => t.Identifier.Text).ToHashSet();
        var helpers = tests.SelectMany(t => t.root.DescendantNodes().OfType<MethodDeclarationSyntax>()).Where(m => !Facts(m).Any()).ToLookup(m => m.Identifier.Text);
        foreach (var (file, root) in tests)
        {
            foreach (var m in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var type = m.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
                if (type == null) continue;
                var facts = Facts(m).ToList();
                bool skipped = facts.Any(a => a.ArgumentList?.Arguments.Any(x => x.NameEquals?.Name.Identifier.Text == "Skip") == true)
                    || m.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => Regex.IsMatch(i.Expression.ToString(), @"^Assert\.Skip$"));
                code.Tests.Add(new TestMethod(Names.Qualified(type), m.Identifier.Text, m, file,
                    code.Traits(m.AttributeLists, file).Concat(code.Traits(type.AttributeLists, file)).ToHashSet(),
                    facts.Count > 0, skipped, Asserts(m, helpers, new HashSet<MethodDeclarationSyntax>()), Mentions(m, type, helpers, ownTypes)));
            }
        }
        return code;
    }

    private static IEnumerable<AttributeSyntax> Facts(MethodDeclarationSyntax m) =>
        m.AttributeLists.SelectMany(l => l.Attributes).Where(a => Regex.IsMatch(Names.Last(a.Name), "(Fact|Theory)(Attribute)?$"));

    private static HashSet<string> Mentions(MethodDeclarationSyntax test, TypeDeclarationSyntax type, ILookup<string, MethodDeclarationSyntax> helpers, HashSet<string> ownTypes)
    {
        var names = new HashSet<string>();
        var todo = new Queue<SyntaxNode>(type.Members.Where(m => m is FieldDeclarationSyntax or ConstructorDeclarationSyntax));
        var seen = new HashSet<SyntaxNode> { test };
        todo.Enqueue(test);
        while (todo.TryDequeue(out var node))
        {
            // Attributes hold the ids the test claims, which prove nothing.
            // A checksum routine that the tests wrote for themselves is not the program's, even with the same name.
            foreach (var n in node.DescendantNodes(x => x is not AttributeListSyntax).OfType<SimpleNameSyntax>())
                if (!ownTypes.Contains(n.Identifier.Text) && !(n.Parent is InvocationExpressionSyntax && helpers.Contains(n.Identifier.Text))) names.Add(n.Identifier.Text);
            foreach (var call in node.DescendantNodes().OfType<InvocationExpressionSyntax>())
                foreach (var h in helpers[Names.Last(call.Expression)].Where(seen.Add)) todo.Enqueue(h);
        }
        return names;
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
                        // [ObservableProperty] makes a property of the field: "isBusy" or "_isBusy" becomes "IsBusy".
                        bool observable = x.AttributeLists.SelectMany(a => a.Attributes).Any(a => Names.Last(a.Name) is "ObservableProperty" or "ObservablePropertyAttribute");
                        foreach (string name in x.Declaration.Variables.Select(v => v.Identifier.Text))
                        {
                            Symbols.Add(new(q, name, x, file, linked));
                            if (observable && name.TrimStart('_') is { Length: > 0 } bare) Symbols.Add(new(q, char.ToUpperInvariant(bare[0]) + bare[1..], x, file, linked));
                        }
                        break;
                }
            }
        }
    }

    /// <summary>Finds "Type", "Type.Member" or "Namespace.Type.Member". Returns an error text when it is missing, ambiguous or a stub.</summary>
    public (string? code, string message, List<Symbol> hits) Verify(string impl)
    {
        string name = impl.Contains('(') ? impl[..impl.IndexOf('(')] : impl.Trim();
        var hits = Symbols.Where(s => Matches(s.Type + (s.Name == "" ? "" : "." + s.Name), name)).ToList();
        if (hits.Count == 0)
            return ("S02", "impl '" + impl + "' does not exist in src/", hits);
        if (hits.Select(h => h.Type).Distinct().Count() > 1)
            return ("S02", "impl '" + impl + "' is ambiguous (" + string.Join(", ", hits.Select(h => h.Type).Distinct()) + "); add the namespace", hits);
        if (!hits.Any(h => IsReal(h.Node)))
            return ("S03", "impl '" + impl + "' has no real body", hits);
        return (null, "", hits);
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
                // Assert.True(true), Assert.NotNull(this) and friends prove nothing.
                if (i.ArgumentList.Arguments.Count > 0 && i.ArgumentList.Arguments.All(a => a.Expression is LiteralExpressionSyntax or ThisExpressionSyntax)) continue;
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

    /// <summary>Calls that only shape a text or look at a value. Any other call counts as work.</summary>
    private static readonly HashSet<string> TextHelpers = new()
    {
        "nameof", "ToString", "Format", "Concat", "Trim", "TrimStart", "TrimEnd", "PadLeft", "PadRight", "ToUpper", "ToLower", "ToUpperInvariant",
        "ToLowerInvariant", "IsNullOrEmpty", "IsNullOrWhiteSpace", "GetFileName", "GetFileNameWithoutExtension"
    };

    public static ParameterListSyntax? ParameterListOrNull(this TypeDeclarationSyntax t) => (t as RecordDeclarationSyntax)?.ParameterList;

    /// <summary>True when the body does no work: it is empty, gives up, returns a constant, waits, or shows a text, with or without conditions around that.</summary>
    public static bool IsInert(BlockSyntax? block, ExpressionSyntax? expression)
    {
        if (expression != null) return Constant(expression) || InertExpression(expression);
        return block == null || block.Statements.All(InertStatement);
    }

    /// <summary>An inert body with a text for the user in it.</summary>
    public static bool IsMessageOnly(BlockSyntax? block, ExpressionSyntax? expression) =>
        IsInert(block, expression) && ((SyntaxNode?)expression ?? block!).DescendantNodesAndSelf().OfType<ExpressionSyntax>().Any(e => IsMessage(e) || IsTextAssignment(e));

    /// <summary>True when an inert body ends by throwing.</summary>
    public static bool GivesUp(BlockSyntax? block, ExpressionSyntax? expression) =>
        IsInert(block, expression) && (expression is ThrowExpressionSyntax || block?.Statements.LastOrDefault() is ThrowStatementSyntax);

    /// <summary>A statement in a catch block that leaves without telling anyone. Debug output does not reach the user.</summary>
    public static bool IsSilentExit(StatementSyntax s) => s switch
    {
        EmptyStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax => true,
        ReturnStatementSyntax r => r.Expression == null || Constant(r.Expression),
        ExpressionStatementSyntax e => e.Expression.ToString() is var text && (text.StartsWith("Debug.") || text.StartsWith("Trace.")),
        BlockSyntax b => b.Statements.All(IsSilentExit),
        _ => false
    };

    private static bool InertStatement(StatementSyntax s) => s switch
    {
        EmptyStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax or LocalFunctionStatementSyntax or ThrowStatementSyntax => true,
        ReturnStatementSyntax r => r.Expression == null || Constant(r.Expression) || InertExpression(r.Expression),
        ExpressionStatementSyntax e => InertExpression(e.Expression),
        LocalDeclarationStatementSyntax l => l.Declaration.Variables.All(v => v.Initializer == null || Plain(v.Initializer.Value)),
        IfStatementSyntax i => Plain(i.Condition) && InertStatement(i.Statement) && (i.Else == null || InertStatement(i.Else.Statement)),
        SwitchStatementSyntax w => Plain(w.Expression) && w.Sections.All(x => x.Statements.All(InertStatement)),
        TryStatementSyntax t => InertStatement(t.Block) && t.Catches.All(c => InertStatement(c.Block)) && (t.Finally == null || InertStatement(t.Finally.Block)),
        BlockSyntax b => b.Statements.All(InertStatement),
        _ => false
    };

    private static bool InertExpression(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax p => InertExpression(p.Expression),
        AwaitExpressionSyntax a => InertExpression(a.Expression),
        ThrowExpressionSyntax => true,
        MemberAccessExpressionSyntax m => m.ToString() is "Task.CompletedTask",
        InvocationExpressionSyntax i => i.Expression.ToString() is "Task.Delay" or "Task.Yield" || IsMessage(e),
        AssignmentExpressionSyntax => IsTextAssignment(e),
        _ => false
    };

    /// <summary>A value that is the same every time.</summary>
    public static bool Constant(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax p => Constant(p.Expression),
        AwaitExpressionSyntax a => Constant(a.Expression),
        CastExpressionSyntax c => Constant(c.Expression),
        LiteralExpressionSyntax or DefaultExpressionSyntax => true,
        PrefixUnaryExpressionSyntax u => Constant(u.Operand),
        BinaryExpressionSyntax b => Constant(b.Left) && Constant(b.Right),
        InterpolatedStringExpressionSyntax s => s.Contents.All(c => c is InterpolatedStringTextSyntax),
        CollectionExpressionSyntax c => c.Elements.Count == 0,
        MemberAccessExpressionSyntax m => m.ToString() is "Task.CompletedTask" or "string.Empty" or "String.Empty",
        InvocationExpressionSyntax i => i.Expression.ToString() is "Task.FromResult" ? i.ArgumentList.Arguments.All(a => Constant(a.Expression))
            : Regex.IsMatch(i.Expression.ToString(), @"^(Array|Enumerable)\.Empty<"),
        ObjectCreationExpressionSyntax o => o.Initializer == null && o.ArgumentList is null or { Arguments.Count: 0 } && Names.Last(o.Type) is "List" or "Dictionary" or "HashSet",
        _ => false
    };

    /// <summary>Reads names and shapes text, but calls nothing that could do work.</summary>
    private static bool Plain(ExpressionSyntax e) => !e.DescendantNodesAndSelf().Any(n => n is AssignmentExpressionSyntax or BaseObjectCreationExpressionSyntax or AwaitExpressionSyntax
        || n is InvocationExpressionSyntax i && !TextHelpers.Contains(Names.Last(i.Expression)));

    private static bool IsText(ExpressionSyntax e) => e.DescendantNodesAndSelf().Any(n => n.IsKind(SyntaxKind.StringLiteralExpression) || n is InterpolatedStringExpressionSyntax);

    /// <summary>Status = "Saved", also with names in it: the text is there whether or not anything was done.</summary>
    private static bool IsTextAssignment(ExpressionSyntax e) =>
        e is AssignmentExpressionSyntax a && a.IsKind(SyntaxKind.SimpleAssignmentExpression) && IsText(a.Right) && Plain(a.Right);

    /// <summary>A message call whose text does not depend on work (no real calls inside its arguments).</summary>
    private static bool IsMessage(ExpressionSyntax e)
    {
        if (e is AwaitExpressionSyntax a) e = a.Expression;
        if (e is not InvocationExpressionSyntax i || !MessageCall.IsMatch(Names.Last(i.Expression)) || !Plain(i.Expression) || !i.ArgumentList.Arguments.All(x => Plain(x.Expression)))
            return false;
        bool text = i.ArgumentList.Arguments.Any(x => IsText(x.Expression));
        // stream.Write(...) and writer.WriteLine(...) fill a file.
        if (Names.Last(i.Expression).StartsWith("Write"))
            return i.Expression is MemberAccessExpressionSyntax w ? w.Expression.ToString() is "Console" or "Console.Out" or "Console.Error" or "Debug" or "Trace" : text;
        // window.ShowDialog(owner) opens a window of the program, which is work; Show("text") is a message.
        return !Names.Last(i.Expression).StartsWith("Show") || text;
    }
}
