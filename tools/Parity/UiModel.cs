using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Parity;

/// <summary>What a form's designer code says about its controls: type, caption, shortcut and where they sit.</summary>
public sealed class UiModel
{
    private readonly Dictionary<string, string> _text = new(), _parent = new(), _shortcut = new(), _location = new(), _menuOwner = new();
    private readonly Dictionary<string, string> _resources = new();
    public Dictionary<string, string> Types { get; } = new();
    public string Title { get; private set; } = "";

    public static UiModel Read(IEnumerable<(string file, TypeDeclarationSyntax node)> parts, Repo repo)
    {
        var m = new UiModel();
        foreach (var (file, node) in parts)
        {
            string stem = Regex.Replace(file, @"(\.designer)?\.cs$", "", RegexOptions.IgnoreCase);
            if (repo.Files.FirstOrDefault(f => f.Key.Equals(stem + ".resx", StringComparison.OrdinalIgnoreCase)) is { Value: not null } resx && m._resources.Count == 0)
            {
                foreach (var d in XDocument.Parse(resx.Value).Root!.Elements("data"))
                    if (d.Element("value") is { } v && d.Attribute("type") == null && d.Attribute("mimetype") == null)
                        m._resources[d.Attribute("name")!.Value] = v.Value;
            }
            foreach (var init in node.Members.OfType<MethodDeclarationSyntax>().Where(x => x.Identifier.Text == "InitializeComponent"))
                m.ReadInitialize(file, init);
        }
        return m;
    }

    private void ReadInitialize(string file, MethodDeclarationSyntax init)
    {
        foreach (var node in init.DescendantNodes())
        {
            if (node is AssignmentExpressionSyntax a && a.IsKind(SyntaxKind.SimpleAssignmentExpression))
            {
                string left = Strip(a.Left.ToString());
                int dot = left.LastIndexOf('.');
                if (dot < 0)
                {
                    if (left == "Text" ) Title = Clean(Evaluate(a.Right) ?? "");
                    else if (a.Right is ObjectCreationExpressionSyntax oc)
                    {
                        Types[left] = Names.Last(oc.Type);
                        _location[left] = file + ":" + (a.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    }
                    continue;
                }
                string owner = left[..dot], property = left[(dot + 1)..];
                switch (property)
                {
                    case "Text" when owner.IndexOf('.') < 0:
                        _text[owner] = Clean(Evaluate(a.Right) ?? "");
                        break;
                    case "HeaderText":
                        _text[owner] = Clean(Evaluate(a.Right) ?? "");
                        break;
                    case "ContextMenuStrip":
                        _menuOwner.TryAdd(Strip(a.Right.ToString()), owner);
                        break;
                    case "ShortcutKeys":
                        var keys = a.Right.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Select(x => x.Name.Identifier.Text)
                            .Where(k => k is not ("Forms" or "Windows" or "Keys" or "None")).Distinct();
                        string combo = string.Join("+", keys.OrderBy(k => k is "Control" ? 0 : k is "Shift" ? 1 : k is "Alt" ? 2 : 3)).Replace("Control", "Ctrl");
                        if (combo != "") _shortcut[owner] = combo;
                        break;
                }
            }
            else if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "Add" or "AddRange" } add } inv)
            {
                string target = Regex.Replace(Strip(add.Expression.ToString()), @"\.?(Items|DropDownItems|Controls|TabPages|Columns)$", "");
                target = Regex.Replace(target, @"\.(Panel1|Panel2|ContentPanel|TopToolStripPanel|LeftToolStripPanel|RightToolStripPanel|BottomToolStripPanel)$", "");
                foreach (var child in inv.ArgumentList.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(x => x.Expression is ThisExpressionSyntax))
                    if (target != "" && target != child.Name.Identifier.Text)
                        _parent[child.Name.Identifier.Text] = target;
            }
        }
    }

    private static string Strip(string s)
    {
        s = Regex.Replace(s, @"\s+", "");
        return s.StartsWith("this.") ? s[5..] : s;
    }

    private string? Evaluate(ExpressionSyntax e)
    {
        if (Constant(e) is { } s)
            return s;
        if (e is InvocationExpressionSyntax i && Names.Last(i.Expression) == "GetString" && i.ArgumentList.Arguments.Count == 1
            && Constant(i.ArgumentList.Arguments[0].Expression) is { } key)
            return _resources.GetValueOrDefault(key);
        return null;
    }

    /// <summary>Value of a string literal or a concatenation of literals; null when it is computed.</summary>
    public static string? Constant(ExpressionSyntax e) => e switch
    {
        LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression) => l.Token.ValueText,
        ParenthesizedExpressionSyntax p => Constant(p.Expression),
        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) && Constant(b.Left) is { } x && Constant(b.Right) is { } y => x + y,
        _ => null
    };

    public static string Clean(string s) => Regex.Replace(s.Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&'), @"\s+", " ").Trim();

    public string? TextOf(string control) => control == "this" ? Title : _text.TryGetValue(control, out var t) && t != "" ? t : null;
    public string? TypeOf(string control) => Types.GetValueOrDefault(control);
    public string? Shortcut(string control) => _shortcut.GetValueOrDefault(control);
    public string Location(string control) => _location.GetValueOrDefault(control, "");
    public bool HasChildren(string control) => _parent.ContainsValue(control);

    /// <summary>Menus, tabs and group boxes on the way to a control, e.g. "File &gt; Import &gt; XDF".</summary>
    public string PathOf(string control)
    {
        var parts = new List<string>();
        var seen = new HashSet<string>();
        if (_text.TryGetValue(control, out var own) && own != "" && IsMenu(control))
            parts.Add(own);
        for (string c = control; _parent.TryGetValue(c, out var p) && seen.Add(p); c = p)
        {
            string type = Types.GetValueOrDefault(p, "");
            if (type == "ContextMenuStrip")
                parts.Add(_menuOwner.TryGetValue(p, out var o) ? "[right-click " + o + "]" : "[context menu " + p + "]");
            else if ((IsMenu(p) || type is "TabPage" or "GroupBox") && _text.TryGetValue(p, out var t) && t != "")
                parts.Add(t);
        }
        parts.Reverse();
        return string.Join(" > ", parts);
    }

    private bool IsMenu(string control) => Types.GetValueOrDefault(control, "").StartsWith("ToolStrip");
}
