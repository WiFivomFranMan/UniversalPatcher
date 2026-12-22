using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Parity;

/// <summary>Reads the original application's source and lists everything that has to exist in the new one.</summary>
public sealed class Inventory
{
    private static readonly string[] WindowBases = { "Form", "UserControl" };
    private static readonly string[] ControlBases =
        { "Control", "Panel", "TreeView", "ToolStripDropDown", "DataGridView", "RichTextBox", "TextBox", "PictureBox", "ListView", "Label", "Button", "ComboBox" };

    /// <summary>Designer controls the user can operate, even when no event is attached to them.</summary>
    private static readonly HashSet<string> Interactive = new()
    {
        "Button", "CheckBox", "RadioButton", "TextBox", "MaskedTextBox", "ComboBox", "NumericUpDown", "DataGridView", "ListView", "ListBox",
        "CheckedListBox", "TreeView", "TreeViewMS", "RichTextBox", "TrackBar", "DateTimePicker", "LinkLabel", "PropertyGrid", "Chart",
        "HScrollBar", "VScrollBar", "ToolStripMenuItem", "ToolStripButton", "ToolStripDropDownButton", "ToolStripSplitButton",
        "ToolStripComboBox", "ToolStripTextBox", "HexPanel", "HexViewControl", "BarGraph", "GDISpeedometer"
    };

    private static readonly HashSet<string> WellKnownUiEvents = new()
    {
        "Click", "DoubleClick", "MouseClick", "MouseDoubleClick", "MouseDown", "MouseUp", "MouseMove", "MouseWheel", "MouseEnter", "MouseLeave",
        "MouseHover", "KeyDown", "KeyUp", "KeyPress", "PreviewKeyDown", "CheckedChanged", "CheckStateChanged", "SelectedIndexChanged",
        "SelectedValueChanged", "SelectionChanged", "SelectionChangeCommitted", "TextChanged", "ValueChanged", "Load", "Shown", "Activated",
        "FormClosing", "FormClosed", "Resize", "ResizeEnd", "SizeChanged", "Paint", "Scroll", "DragDrop", "DragEnter", "DragOver", "ItemDrag",
        "Tick", "Enter", "Leave", "GotFocus", "LostFocus", "Validating", "Validated", "AfterSelect", "BeforeSelect", "AfterCheck", "BeforeExpand",
        "AfterExpand", "NodeMouseClick", "NodeMouseDoubleClick", "NodeMouseHover", "ItemClicked", "ItemChecked", "ItemCheck", "ItemActivate",
        "ItemSelectionChanged", "ColumnClick", "ColumnWidthChanged", "ColumnDisplayIndexChanged", "ColumnHeaderMouseClick", "RowHeaderMouseClick",
        "RowHeaderMouseDoubleClick", "RowEnter", "RowsAdded", "RowsRemoved", "UserAddedRow", "UserDeletedRow", "UserDeletingRow", "CellClick",
        "CellContentClick", "CellContentDoubleClick", "CellDoubleClick", "CellMouseClick", "CellMouseDoubleClick", "CellMouseDown", "CellMouseUp",
        "CellMouseMove", "CellMouseEnter", "CellMouseLeave", "CellBeginEdit", "CellEndEdit", "CellValueChanged", "CellValueNeeded",
        "CellFormatting", "CellPainting", "CellValidating", "CellToolTipTextNeeded", "CurrentCellDirtyStateChanged", "CurrentCellChanged",
        "EditingControlShowing", "DataError", "DataBindingComplete", "DrawItem", "DrawNode", "DrawSubItem", "DrawColumnHeader", "MeasureItem",
        "DropDown", "DropDownOpening", "DropDownClosed", "Opening", "Opened", "Closing", "Closed", "LinkClicked", "SplitterMoved", "SplitterMoving",
        "Selected", "Selecting", "Deselecting", "Popup", "Draw", "HelpRequested", "PropertyValueChanged", "AxisViewChanged", "CursorPositionChanged",
        "PostPaint", "GetToolTipText", "VisibleChanged", "LocationChanged", "ColumnAdded", "Scrolled", "Apply"
    };

    private sealed class TypeEntry
    {
        public string Qualified = "";
        public string Simple = "";
        public TypeEntry? Outer;
        public List<(string file, TypeDeclarationSyntax node)> Parts = new();
        public List<string> Bases = new();
        public string Ui = "";      // "window", "control" or "" for engine types
        public TypeEntry Outermost => Outer?.Outermost ?? this;
        public IEnumerable<MethodDeclarationSyntax> Methods => Parts.SelectMany(p => p.node.Members.OfType<MethodDeclarationSyntax>());
    }

    private readonly Repo _repo;
    private readonly Dictionary<string, TypeEntry> _types = new();
    private readonly Dictionary<SyntaxNode, TypeEntry> _byNode = new();
    private readonly Dictionary<SyntaxTree, string> _files = new();
    private readonly Dictionary<TypeEntry, UiModel> _ui = new();
    private readonly SortedDictionary<string, Row> _rows = new(StringComparer.Ordinal);
    private readonly HashSet<string> _declaredEvents = new();
    private readonly List<(string file, CompilationUnitSyntax root)> _trees = new();

    /// <summary>Things the parser could not tie down. Shown to the user; never silently ignored.</summary>
    public List<string> Warnings { get; } = new();
    public int EnumCount { get; private set; }

    /// <summary>Methods and properties per original class, by qualified name.</summary>
    public Dictionary<string, List<string>> Members => _types.ToDictionary(t => t.Key, t => t.Value.Parts.SelectMany(p => p.node.Members)
        .Select(m => m switch { MethodDeclarationSyntax x => x.Identifier.Text, PropertyDeclarationSyntax x => x.Identifier.Text, _ => "" }).Where(n => n != "").Distinct().ToList());

    private Inventory(Repo repo) => _repo = repo;

    public static (List<Row> rows, Inventory info) Build(Repo repo)
    {
        var inv = new Inventory(repo);
        inv.Parse();
        inv.UiSubscriptions();
        inv.FormsAndMethods();
        inv.InteractiveControls();
        inv.EngineTypes();
        inv.Settings();
        inv.CommandLine();
        inv.ScriptCommands();
        inv.Formats();
        inv.Devices();
        inv.NativeCode();
        return (inv._rows.Values.ToList(), inv);
    }

    // ---- parsing ---------------------------------------------------------------------------------------------

    private void Parse()
    {
        foreach (string file in _repo.LegacyFiles)
        {
            var tree = CSharpSyntaxTree.ParseText(_repo.Files[file], new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: new[] { "TRACE" }), file);
            var root = tree.GetCompilationUnitRoot();
            _files[tree] = file;
            _trees.Add((file, root));
            EnumCount += root.DescendantNodes().OfType<EnumDeclarationSyntax>().Count();
            foreach (var node in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                string qualified = Names.Qualified(node);
                if (!_types.TryGetValue(qualified, out TypeEntry? t))
                    _types[qualified] = t = new TypeEntry { Qualified = qualified, Simple = node.Identifier.Text };
                t.Parts.Add((file, node));
                _byNode[node] = t;
                if (node.BaseList != null)
                    t.Bases.AddRange(node.BaseList.Types.Select(b => Names.Last(b.Type)));
                if (node.Parent is TypeDeclarationSyntax outer)
                    t.Outer = _byNode[outer];
            }
            foreach (var e in root.DescendantNodes().OfType<EventFieldDeclarationSyntax>())
                _declaredEvents.UnionWith(e.Declaration.Variables.Select(v => v.Identifier.Text));
        }

        foreach (var t in _types.Values)
            t.Ui = UiKind(t, new HashSet<TypeEntry>());
        foreach (var g in _types.Values.Where(t => t.Ui != "").GroupBy(t => t.Simple, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            Warnings.Add("Two UI classes share the name " + g.Key + ": " + string.Join(", ", g.Select(t => t.Qualified)));
    }

    private string UiKind(TypeEntry t, HashSet<TypeEntry> seen)
    {
        if (!seen.Add(t))
            return "";
        foreach (string b in t.Bases)
        {
            if (WindowBases.Contains(b)) return "window";
            if (ControlBases.Contains(b)) return "control";
            var parent = _types.Values.FirstOrDefault(x => x.Simple == b && x != t);
            if (parent != null && UiKind(parent, seen) is { Length: > 0 } k) return k;
        }
        return "";
    }

    private UiModel Ui(TypeEntry t)
    {
        if (!_ui.TryGetValue(t, out UiModel? m))
            _ui[t] = m = UiModel.Read(t.Parts.Select(p => (p.file, p.node)), _repo);
        return m;
    }

    private string Where(SyntaxNode n) => _files[n.SyntaxTree] + ":" + (n.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
    private static int LineCount(SyntaxNode n)
    {
        var s = n.GetLocation().GetLineSpan();
        return s.EndLinePosition.Line - s.StartLinePosition.Line + 1;
    }

    /// <summary>Hash of the code without comments, whitespace or line endings, so only real changes count.</summary>
    public static string Hash(IEnumerable<SyntaxNode> nodes)
    {
        var sb = new StringBuilder();
        foreach (var n in nodes)
            foreach (var tok in n.DescendantTokens())
                sb.Append(tok.Text.Replace("\r\n", "\n")).Append('\u0001');
        return Hash(sb.ToString());
    }
    public static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..10].ToLowerInvariant();

    /// <summary>The same subscription made in several places (designer, then re-attached in code) is one feature.</summary>
    private void Add(Row r) => _rows.TryAdd(r.Id, r);

    // ---- actions and events ----------------------------------------------------------------------------------

    private void UiSubscriptions()
    {
        // Designer files first, so that the designer's own wiring provides the reported location.
        foreach (var (file, root) in _trees.OrderBy(t => t.file.EndsWith("designer.cs", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(t => t.file, StringComparer.Ordinal))
        {
            var ordinals = new Dictionary<string, int>();
            foreach (var node in root.DescendantNodes())
            {
                switch (node)
                {
                    case AssignmentExpressionSyntax a when a.IsKind(SyntaxKind.AddAssignmentExpression):
                        Subscription(a, ordinals);
                        break;
                    case InvocationExpressionSyntax inv when inv.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Add" or "Insert" } ma
                                                             && Names.Last(ma.Expression) is "Items" or "DropDownItems" or "MenuItems":
                        ItemWithHandler(inv, inv.ArgumentList.Arguments, ordinals);
                        break;
                    case ObjectCreationExpressionSyntax oc when oc.ArgumentList != null && Names.Last(oc.Type) is "ToolStripMenuItem" or "ToolStripButton" or "MenuItem":
                        ItemWithHandler(oc, ((ObjectCreationExpressionSyntax)node).ArgumentList!.Arguments, ordinals);
                        break;
                }
            }
        }
    }

    private TypeEntry? EnclosingType(SyntaxNode n) =>
        n.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault() is { } t ? _byNode[t] : null;

    private static string EnclosingMember(SyntaxNode n) => n.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault() switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        ConstructorDeclarationSyntax => "ctor",
        PropertyDeclarationSyntax p => p.Identifier.Text,
        _ => "init"
    };

    private void Subscription(AssignmentExpressionSyntax a, Dictionary<string, int> ordinals)
    {
        var type = EnclosingType(a);
        if (type == null)
            return;
        string evt = Names.Last(a.Left);
        ExpressionSyntax? owner = a.Left is MemberAccessExpressionSyntax ma ? ma.Expression : null;
        ExpressionSyntax right = Unwrap(a.Right);
        bool uiName = WellKnownUiEvents.Contains(evt);
        bool delegateCreation = false;
        if (right is ObjectCreationExpressionSyntax oc && oc.ArgumentList?.Arguments.Count == 1 && (Names.Last(oc.Type).EndsWith("Handler") || uiName))
        {
            right = Unwrap(oc.ArgumentList.Arguments[0].Expression);
            delegateCreation = true;
        }

        bool lambda = right is AnonymousFunctionExpressionSyntax;
        string handler = lambda ? "" : right is IdentifierNameSyntax or MemberAccessExpressionSyntax ? Names.Last(right) : "";
        var method = handler == "" ? null : FindMethod(type, handler);
        if (!lambda && !delegateCreation && !(handler != "" && (method != null || uiName || _declaredEvents.Contains(evt))))
            return;     // plain arithmetic or string +=

        Emit(a, type, ControlName(owner), evt, right, handler, method, uiName, ordinals, null);
    }

    private void ItemWithHandler(SyntaxNode node, SeparatedSyntaxList<ArgumentSyntax> args, Dictionary<string, int> ordinals)
    {
        var type = EnclosingType(node);
        if (type == null || args.Count < 2)
            return;
        foreach (var arg in args.Skip(1))
        {
            var e = Unwrap(arg.Expression);
            if (e is ObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: 1 } oc && Names.Last(oc.Type).EndsWith("Handler"))
                e = Unwrap(oc.ArgumentList!.Arguments[0].Expression);
            string handler = e is IdentifierNameSyntax or MemberAccessExpressionSyntax ? Names.Last(e) : "";
            var method = handler == "" ? null : FindMethod(type, handler);
            if (e is not AnonymousFunctionExpressionSyntax && method == null)
                continue;
            string text = TextOf(args[0].Expression);
            string target = node.Parent switch
            {
                AssignmentExpressionSyntax asg => ControlName(asg.Left),
                EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax v } => v.Identifier.Text,
                _ => "item(" + Regex.Replace(text, @"[^A-Za-z0-9]+", "-").Trim('-') + ")"
            };
            Emit(node, type, target, "Click", e, handler, method, true, ordinals, text);
        }
    }

    private void Emit(SyntaxNode at, TypeEntry type, string control, string evt, ExpressionSyntax right, string handler,
        MethodDeclarationSyntax? method, bool uiName, Dictionary<string, int> ordinals, string? textOverride)
    {
        string file = _files[at.SyntaxTree];
        var owner = type.Outermost;
        bool device = file.StartsWith("Source/DataLogger/Devices/") && owner.Ui == "";
        bool action = uiName && !device;
        string kind = action ? "action" : "event";
        var ui = Ui(owner.Ui != "" ? owner : type);

        string id = kind + ":" + owner.Simple + "." + (type == owner ? "" : type.Simple + ".");
        if (handler == "")
        {
            id += EnclosingMember(at) + "()." + control + "." + evt + ">lambda";
            int n = ordinals[id] = ordinals.GetValueOrDefault(id) + 1;
            if (n > 1) id += "#" + n;
        }
        else
        {
            id += control + "." + evt;
            string a = control + "_" + evt, b = type.Simple + "_" + evt;
            bool conventional = Same(handler, a) || (control == "this" && Same(handler, b));
            if (!conventional) id += ">" + handler;
        }

        SyntaxNode? body = handler == "" ? right : method;
        if (body == null)
            Warnings.Add("Handler " + handler + " of " + id + " is not declared in " + type.Simple + " (" + Where(at) + ")");

        // The Text of a designer input box is its content, not a caption, so code assignments only count for controls made in code.
        string text = textOverride ?? ui.TextOf(control) ?? (ui.TypeOf(control) == null ? LocalText(at, control) : null) ?? "";
        if (text == "" && ui.TypeOf(control) is { } ct) text = "[" + ct + "]";
        if (ui.Shortcut(control) is { } keys) text += " [" + keys + "]";
        Add(new Row
        {
            Id = id, Group = action ? owner.Simple : owner.Ui != "" ? owner.Simple : "_events", Form = owner.Simple, Control = control, Event = evt,
            Handler = handler == "" ? "(lambda)" : handler, Text = text, Path = control == "this" ? ui.Title : ui.PathOf(control),
            Legacy = Where(at), Lines = body == null ? "" : LineCount(body).ToString(), Hash = body == null ? "" : Hash(new[] { body })
        });
        if (handler != "" && method != null)
            _handlers.Add(method);

        static bool Same(string x, string y) => x == y || (x.Length == y.Length && x.Length > 0 && char.ToUpperInvariant(x[0]) == char.ToUpperInvariant(y[0]) && x[1..] == y[1..]);
    }
    private readonly HashSet<MethodDeclarationSyntax> _handlers = new();

    private static MethodDeclarationSyntax? FindMethod(TypeEntry type, string name)
    {
        for (TypeEntry? t = type; t != null; t = t.Outer)
        {
            var hits = t.Methods.Where(m => m.Identifier.Text == name).ToList();
            if (hits.Count > 0)
                return hits.FirstOrDefault(m => m.ParameterList.Parameters.Count == 2) ?? hits[0];
        }
        return null;
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax e)
    {
        while (true)
        {
            if (e is ParenthesizedExpressionSyntax p) e = p.Expression;
            else if (e is CastExpressionSyntax c) e = c.Expression;
            else return e;
        }
    }

    private static string ControlName(ExpressionSyntax? e)
    {
        if (e == null || e is ThisExpressionSyntax)
            return "this";
        string s = Regex.Replace(e.ToString(), @"\s+", "");
        return s.StartsWith("this.") ? s[5..] : s;
    }

    /// <summary>Caption of a control that is created in code, looked up in the method that attaches the event.</summary>
    private static string? LocalText(SyntaxNode at, string control)
    {
        var member = at.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
        if (member == null)
            return null;
        string? last = null;
        foreach (var n in member.DescendantNodes().TakeWhile(n => n.SpanStart <= at.SpanStart || last == null))
        {
            ExpressionSyntax? value = n switch
            {
                VariableDeclaratorSyntax v when v.Identifier.Text == control => v.Initializer?.Value,
                AssignmentExpressionSyntax asg when asg.IsKind(SyntaxKind.SimpleAssignmentExpression) && ControlName(asg.Left) == control => asg.Right,
                AssignmentExpressionSyntax asg when asg.IsKind(SyntaxKind.SimpleAssignmentExpression) && ControlName(asg.Left) == control + ".Text" => asg.Right,
                _ => null
            };
            if (value == null)
                continue;
            if (n is AssignmentExpressionSyntax t && ControlName(t.Left) == control + ".Text")
                last = TextOf(value);
            else if (value is ObjectCreationExpressionSyntax oc)
            {
                var init = oc.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>().FirstOrDefault(x => x.Left.ToString() == "Text");
                if (init != null) last = TextOf(init.Right);
                else if (oc.ArgumentList?.Arguments.Count > 0 && Names.Last(oc.Type).Contains("Item")) last = TextOf(oc.ArgumentList.Arguments[0].Expression);
            }
        }
        return last;
    }

    /// <summary>A literal caption, or the expression that computes it, marked with "=".</summary>
    private static string TextOf(ExpressionSyntax e) => UiModel.Constant(e) is { } s ? UiModel.Clean(s) : "=" + Regex.Replace(e.ToString(), @"\s+", " ");

    // ---- forms, methods, controls ----------------------------------------------------------------------------

    /// <summary>Marks code the original contains but never runs, so that leaving it out can be decided instead of overlooked.</summary>
    public const string NeverCalled = "(never called)";

    private void FormsAndMethods()
    {
        var referenced = _trees.SelectMany(x => x.root.DescendantNodes().OfType<SimpleNameSyntax>()).Select(i => i.Identifier.Text).ToHashSet();
        foreach (var t in _types.Values.Where(t => t.Ui != "" && t.Outer == null))
        {
            var ui = Ui(t);
            var main = t.Parts.OrderBy(p => p.file.EndsWith("designer.cs", StringComparison.OrdinalIgnoreCase) ? 1 : 0).First();
            Add(new Row
            {
                Id = "form:" + t.Simple, Group = t.Simple, Form = t.Simple, Text = ui.Title, Path = t.Ui == "control" ? "custom control (" + string.Join(", ", t.Bases) + ")" : "",
                Legacy = Where(main.node), Lines = t.Parts.Sum(p => LineCount(p.node)).ToString(), Hash = Hash(ui.Title + "|" + string.Join(",", t.Bases))
            });
            foreach (var (_, node) in t.Parts)
            {
                foreach (var member in node.Members)
                {
                    string? name = member switch
                    {
                        MethodDeclarationSyntax m when m.Identifier.Text == "InitializeComponent" => null,
                        MethodDeclarationSyntax m when m.Identifier.Text == "Dispose" && _files[m.SyntaxTree].EndsWith("designer.cs", StringComparison.OrdinalIgnoreCase) => null,
                        MethodDeclarationSyntax m when _handlers.Contains(m) => null,
                        MethodDeclarationSyntax m => m.Identifier.Text + Params(m.ParameterList),
                        ConstructorDeclarationSyntax c => "ctor" + Params(c.ParameterList),
                        PropertyDeclarationSyntax p when p.ExpressionBody != null || p.AccessorList?.Accessors.Any(x => x.Body != null || x.ExpressionBody != null) == true => "prop " + p.Identifier.Text,
                        _ => null
                    };
                    if (name != null)
                        Add(new Row
                        {
                            Id = "method:" + t.Simple + "." + name, Group = t.Simple, Form = t.Simple, Handler = name, Legacy = Where(member),
                            Event = member is MethodDeclarationSyntax u && !u.Modifiers.Any(SyntaxKind.OverrideKeyword) && !referenced.Contains(u.Identifier.Text) ? NeverCalled : "",
                            Lines = LineCount(member).ToString(), Hash = Hash(new[] { member })
                        });
                }
            }
        }

        var created = _trees.SelectMany(x => x.root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()).Select(o => Names.Last(o.Type)).ToHashSet();
        foreach (var t in _types.Values.Where(t => t.Ui == "window" && t.Outer == null && !created.Contains(t.Simple)))
            Warnings.Add("Form is never opened by the original's code: " + t.Simple + " (" + t.Parts[0].file + ")");

        // Dialogs built in code with "new Form { ... }", often inside classes that are not forms themselves.
        foreach (var (_, root) in _trees)
        {
            var seen = new Dictionary<string, int>();
            foreach (var oc in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Where(o => Names.Last(o.Type) == "Form"))
            {
                var type = EnclosingType(oc);
                if (type == null) continue;
                string id = "form:" + type.Outermost.Simple + "." + EnclosingMember(oc) + "()/dialog";
                int n = seen[id] = seen.GetValueOrDefault(id) + 1;
                string control = oc.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax v } ? v.Identifier.Text : "";
                var member = oc.Ancestors().OfType<MemberDeclarationSyntax>().First();
                Add(new Row
                {
                    Id = n > 1 ? id + "#" + n : id, Group = type.Outermost.Simple, Form = type.Outermost.Simple, Control = control,
                    Text = control == "" ? "" : LocalText(member.DescendantNodes().Last(), control) ?? "", Path = "dialog built in code",
                    Legacy = Where(oc), Lines = LineCount(member).ToString(), Hash = Hash(new[] { member })
                });
            }
        }
    }

    private static string Params(ParameterListSyntax p) => "(" + string.Join(",", p.Parameters.Select(x => Regex.Replace(x.Type?.ToString() ?? "", @"\s+", ""))) + ")";

    private void InteractiveControls()
    {
        foreach (var t in _types.Values.Where(t => t.Ui != "" && t.Outer == null))
        {
            var ui = Ui(t);
            var used = t.Parts.SelectMany(p => p.node.Members.Where(m => m is not MethodDeclarationSyntax { Identifier.Text: "InitializeComponent" } and not FieldDeclarationSyntax))
                .SelectMany(m => m.DescendantNodes().OfType<IdentifierNameSyntax>()).Select(i => i.Identifier.Text).ToHashSet();
            var wired = _rows.Values.Where(r => r.Kind == "action" && r.Form == t.Simple).Select(r => r.Control).ToHashSet();
            foreach (var (name, type) in ui.Types.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (!Interactive.Contains(type) || wired.Contains(name) || ui.HasChildren(name))
                    continue;
                string text = ui.TextOf(name) ?? "";
                if (ui.Shortcut(name) is { } keys) text += " [" + keys + "]";
                Add(new Row
                {
                    Id = "control:" + t.Simple + "." + name, Group = t.Simple, Form = t.Simple, Control = name, Text = text == "" ? "[" + type + "]" : text,
                    Handler = used.Contains(name) ? "" : "(not used by the form's code)", Path = ui.PathOf(name), Legacy = ui.Location(name), Hash = Hash(type + "|" + text), Notes = ""
                });
            }
        }
    }

    // ---- everything else -------------------------------------------------------------------------------------

    private void EngineTypes()
    {
        foreach (var t in _types.Values)
        {
            if (t.Ui != "" && t.Outer == null) continue;
            if (t.Parts.All(p => p.file.StartsWith("Source/Properties/"))) continue;   // generated resources/settings
            var first = t.Parts[0];
            Add(new Row
            {
                Id = "engine:" + t.Qualified, Group = "_engine", Form = t.Outermost.Ui != "" ? t.Outermost.Simple : "", Handler = t.Simple,
                Text = first.node.Keyword.Text + (t.Bases.Count > 0 ? " : " + string.Join(", ", t.Bases.Distinct()) : ""), Path = first.file,
                Legacy = Where(first.node), Lines = t.Parts.Sum(p => LineCount(p.node)).ToString(), Hash = Hash(t.Parts.Select(p => p.node))
            });
        }
    }

    private void Settings()
    {
        var settings = _types.Values.FirstOrDefault(t => t.Simple == "UpatcherSettings");
        if (settings == null) return;
        foreach (var p in settings.Parts.SelectMany(x => x.node.Members.OfType<PropertyDeclarationSyntax>()))
        {
            if (!p.Modifiers.Any(SyntaxKind.PublicKeyword) || p.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)) != true) continue;
            if (p.AttributeLists.ToString().Contains("XmlIgnore")) continue;
            Add(new Row { Id = "setting:" + p.Identifier.Text, Group = "_settings", Control = p.Identifier.Text, Text = p.Type.ToString(), Legacy = Where(p), Hash = Hash(p.Type + " " + p.Identifier.Text) });
        }
    }

    private void CommandLine()
    {
        var startup = _types.Values.Where(t => t.Simple == "Upatcher").SelectMany(t => t.Methods).FirstOrDefault(m => m.Identifier.Text == "Startup");
        if (startup == null) return;
        void Cli(string id, SyntaxNode at, SyntaxNode? body, string text) => Add(new Row
        {
            Id = "cli:" + id, Group = "_cli", Text = text, Legacy = Where(at), Lines = body == null ? "" : LineCount(body).ToString(), Hash = Hash(new[] { body ?? at })
        });
        foreach (var s in startup.DescendantNodes().OfType<IfStatementSyntax>())
        {
            foreach (var lit in s.Condition.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)))
            {
                var index = s.Condition.DescendantNodes().OfType<ElementAccessExpressionSyntax>().FirstOrDefault(e => e.Expression.ToString() == "args");
                if (index != null)
                    Cli("arg" + index.ArgumentList.Arguments[0] + "/" + lit.Token.ValueText, s, s.Statement, "argument " + (int.Parse(index.ArgumentList.Arguments[0].ToString()) + 1) + " contains \"" + lit.Token.ValueText + "\"");
            }
        }
        foreach (var sec in startup.DescendantNodes().OfType<SwitchSectionSyntax>())
            foreach (var label in sec.Labels.OfType<CaseSwitchLabelSyntax>())
                Cli("none/" + Names.Last(label.Value), sec, sec, "no arguments, OpenInStartup setting = " + Names.Last(label.Value));
    }

    private void ScriptCommands()
    {
        var script = _types.Values.FirstOrDefault(t => t.Simple == "OBDScript");
        if (script == null) return;
        void Cmd(string name, SyntaxNode at, SyntaxNode body, string text) => Add(new Row
        {
            Id = "script:" + name, Group = "_script", Control = name, Text = text, Legacy = Where(at), Lines = LineCount(body).ToString(), Hash = Hash(new[] { body })
        });
        foreach (var m in script.Methods.Where(m => m.Identifier.Text is "HandleLine" or "UploadScript"))
        {
            foreach (var s in m.DescendantNodes().OfType<IfStatementSyntax>())
            {
                var names = s.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "StartsWith" } a && Regex.IsMatch(a.Expression.ToString(), @"^Line(\.ToLower\(\))?$"))
                    .Select(i => ((i.ArgumentList.Arguments[0].Expression as LiteralExpressionSyntax)?.Token.ValueText ?? "").TrimEnd(':')).Where(n => n != "").ToList();
                foreach (string name in names)
                {
                    if (m.Identifier.Text == "UploadScript" && name == "#") continue;
                    string note = m.Identifier.Text == "UploadScript" && name == "connect" ? "connect (skipped on the first line)" : name;
                    Cmd(note, s, s.Statement, names.Count > 1 ? "same as " + string.Join(", ", names.Where(x => x != name)) : "");
                    foreach (var label in s.Statement.DescendantNodes().OfType<CaseSwitchLabelSyntax>().Where(l => l.Value is LiteralExpressionSyntax))
                        Cmd(name + "/" + ((LiteralExpressionSyntax)label.Value).Token.ValueText, label, label.Parent!, "");
                }
                if (names.Count > 0 && s.Else?.Statement is BlockSyntax last && last.ToString().Contains("blchk"))
                    Cmd("<hex data>", last, last, "raw message: variables, key, blchk, :responses, :p, :timeout");
            }
        }
        if (!_rows.ContainsKey("script:<hex data>"))
            Warnings.Add("OBDScript: the branch that sends raw hex data was not found");
    }

    /// <summary>Differences between Script_Commands.txt and the commands the code really handles.</summary>
    public static (List<string> undocumented, List<string> unhandled) CompareScriptDocs(Repo repo, IEnumerable<Row> rows)
    {
        var handled = rows.Where(r => r.Kind == "script" && !r.Control.Contains('/') && Regex.IsMatch(r.Control, "^[a-z]+$")).Select(r => r.Control).ToHashSet();
        var documented = new HashSet<string>();
        if (repo.Files.TryGetValue("Script_Commands.txt", out string? doc))
            foreach (string line in doc.Split('\n'))
                if (Regex.Match(line.Trim(), @"^([a-z]+|IOCTL)(?=[:<]|$)") is { Success: true } m)
                    documented.Add(m.Value.ToLowerInvariant());
        return (handled.Except(documented).OrderBy(x => x, StringComparer.Ordinal).ToList(), documented.Except(handled).OrderBy(x => x, StringComparer.Ordinal).ToList());
    }

    private void Formats()
    {
        // 1. Named file types (Helpers.*Filter), with how they are used.
        var usage = new Dictionary<string, HashSet<string>>();
        foreach (var (_, root) in _trees)
            foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                foreach (var a in inv.ArgumentList.Arguments.Where(a => a.Expression is IdentifierNameSyntax or MemberAccessExpressionSyntax && Names.Last(a.Expression).EndsWith("Filter")))
                    (usage.TryGetValue(Names.Last(a.Expression), out var set) ? set : usage[Names.Last(a.Expression)] = new()).Add(Names.Last(inv.Expression).Contains("Save") ? "save" : "open");
        foreach (var f in _types.Values.Where(t => t.Simple == "Helpers").SelectMany(t => t.Parts).SelectMany(p => p.node.Members.OfType<FieldDeclarationSyntax>()))
            foreach (var v in f.Declaration.Variables.Where(v => v.Identifier.Text.EndsWith("Filter") && v.Initializer != null))
            {
                string name = v.Identifier.Text;
                string how = usage.TryGetValue(name, out var u) ? string.Join("+", u.OrderBy(x => x)) : "not referenced";
                Add(new Row { Id = "format:filter/" + name, Group = "_formats", Control = name, Event = how, Text = UiModel.Constant(v.Initializer!.Value) ?? v.Initializer.Value.ToString(), Legacy = Where(v), Hash = Hash(v.Initializer.Value.ToString()) });
            }
        // 2. Every file extension offered in a dialog or tested for.
        var ext = new SortedDictionary<string, SyntaxNode>(StringComparer.Ordinal);
        // 3. Every XML document type that is read or written.
        var xml = new SortedDictionary<string, SyntaxNode>(StringComparer.Ordinal);
        foreach (var (_, root) in _trees)
        {
            foreach (var lit in root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)))
            {
                foreach (Match m in Regex.Matches(lit.ValueText, @"\*\.([A-Za-z0-9]{2,10})\b"))
                    ext.TryAdd(m.Groups[1].Value.ToLowerInvariant(), lit.Parent!);
                if (Regex.Match(lit.ValueText, @"^[\w\- ]+\.(mdb|dll|exe|zip|adx|ds|json|png|ico)$", RegexOptions.IgnoreCase) is { Success: true } f && f.Groups[1].Value.ToLowerInvariant() is "mdb" or "adx")
                    ext.TryAdd(f.Groups[1].Value.ToLowerInvariant(), lit.Parent!);
            }
            foreach (var oc in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Where(o => Names.Last(o.Type) == "XmlSerializer"))
                if (oc.ArgumentList?.Arguments.FirstOrDefault()?.Expression is TypeOfExpressionSyntax to)
                    xml.TryAdd(Regex.Replace(to.Type.ToString(), @"\b\w+\.(?=\w)|\s", ""), oc);
                else
                    Warnings.Add("XML type decided at run time: " + Where(oc) + " " + oc.ArgumentList);
        }
        foreach (var (e, at) in ext)
            Add(new Row { Id = "format:ext/" + e, Group = "_formats", Control = "." + e, Text = "file extension", Legacy = Where(at), Hash = Hash(e) });
        foreach (var (x, at) in xml)
            Add(new Row { Id = "format:xml/" + x, Group = "_formats", Control = x, Text = "XML document", Legacy = Where(at), Hash = Hash(x) });
    }

    private void Devices()
    {
        void Enum(string name, string prefix, string text)
        {
            foreach (var (_, root) in _trees)
                foreach (var e in root.DescendantNodes().OfType<EnumDeclarationSyntax>().Where(e => e.Identifier.Text == name))
                    foreach (var m in e.Members)
                        Add(new Row { Id = "device:" + prefix + "/" + m.Identifier.Text, Group = "_devices", Control = m.Identifier.Text, Text = text, Legacy = Where(m), Hash = Hash(m.Identifier.Text) });
        }
        Enum("LoggingDevType", "type", "logger device type");
        Enum("LoggingProtocol", "protocol", "logger protocol");
        Enum("iPortType", "port", "connection type");
        Enum("WBType", "wideband", "wideband controller");
        var roots = new HashSet<string> { "Device", "IPort", "SerialDevice", "ElmDeviceImplementation" };
        foreach (var t in _types.Values.Where(t => t.Bases.Any(roots.Contains) || t.Simple == "ElmDeviceImplementation"))
        {
            if (t.Parts[0].node is InterfaceDeclarationSyntax) continue;
            var constant = t.Parts.SelectMany(p => p.node.Members.OfType<FieldDeclarationSyntax>()).SelectMany(f => f.Declaration.Variables).FirstOrDefault(v => v.Identifier.Text == "DeviceType" || v.Identifier.Text == "PortType");
            Add(new Row
            {
                Id = "device:driver/" + t.Simple, Group = "_devices", Control = t.Simple, Text = constant?.Initializer != null ? UiModel.Constant(constant.Initializer.Value) ?? "" : "driver class",
                Legacy = Where(t.Parts[0].node), Lines = t.Parts.Sum(p => LineCount(p.node)).ToString(), Hash = Hash(t.Parts.Select(p => p.node))
            });
        }
    }

    /// <summary>
    /// Functions outside the original's C# source: Windows calls, libraries loaded while running, and libraries without source here.
    /// One item per function and class that uses it, because each use has to be replaced on its own.
    /// </summary>
    private void NativeCode()
    {
        var calls = _trees.SelectMany(t => t.root.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToLookup(i => Names.Last(i.Expression));
        void Native(string library, string function, TypeEntry user, SyntaxNode at, SyntaxNode[] code, bool called, string text) => Add(new Row
        {
            Id = "native:" + library + "/" + function + ">" + user.Simple, Group = "_native", Form = user.Outermost.Ui != "" ? user.Outermost.Simple : "", Control = library, Event = called ? "" : NeverCalled,
            Handler = function, Text = text, Legacy = Where(at), Hash = library == "UpTools.dll" ? Hash(Hash(code) + UpToolsSource()) : Hash(code)
        });

        foreach (var t in _types.Values)
        {
            // 1. [DllImport]
            foreach (var g in t.Methods.Where(m => m.Modifiers.Any(SyntaxKind.ExternKeyword)).GroupBy(m => m.Identifier.Text))
            {
                var import = g.First().AttributeLists.SelectMany(l => l.Attributes).First(a => Names.Last(a.Name) == "DllImport");
                string library = (UiModel.Constant(import.ArgumentList!.Arguments[0].Expression) ?? "?").ToLowerInvariant();
                // A call belongs to the caller's own declaration when it has one, and to everyone's otherwise.
                bool called = calls[g.Key].Any(c => EnclosingType(c) is { } from && (from == t || !Declares(from, g.Key)) && c.ArgumentList.Arguments.Count == g.First().ParameterList.Parameters.Count
                    && (c.Expression is not MemberAccessExpressionSyntax m || Names.Last(m.Expression) == t.Simple));
                Native(library.EndsWith(".dll") ? library : library + ".dll", g.Key, t, g.First(), g.ToArray<SyntaxNode>(), called, "Windows function");
            }

            // 2. LoadLibrary("x.dll") and GetProcAddress(..., "Function")
            var own = t.Parts.SelectMany(p => p.node.Members.Where(m => m is not TypeDeclarationSyntax)).SelectMany(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToList();
            string? dll = own.Where(i => Names.Last(i.Expression) == "LoadLibrary" && i.ArgumentList.Arguments.Count == 1).Select(i => UiModel.Constant(i.ArgumentList.Arguments[0].Expression)).FirstOrDefault(s => s != null);
            foreach (var i in own.Where(i => Names.Last(i.Expression) == "GetProcAddress" && i.ArgumentList.Arguments.Count == 2))
            {
                if (UiModel.Constant(i.ArgumentList.Arguments[1].Expression) is not { } function)
                {
                    Warnings.Add("Native function chosen while running: " + Where(i));
                    continue;
                }
                // "driver" stands for a library the user's hardware brings along, such as a J2534 driver.
                Native(LibraryName(dll), function, t, i, new SyntaxNode[] { i }, WrapperIsCalled(t, i, calls), dll == null ? "function of a vendor's driver" : "function of a library loaded while running");
            }
        }

        // 3. Libraries the project refers to by name without a "using", so that every use shows as Library.Type.Method.
        var references = _repo.Files.TryGetValue(Repo.LegacyProject, out string? project)
            ? Regex.Matches(project, "<Reference Include=\"([^,\"]+)[^>]*>(?:(?!</Reference>).)*<HintPath>", RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToHashSet() : new();
        foreach (var i in calls.SelectMany(c => c).Where(i => i.Expression is MemberAccessExpressionSyntax))
        {
            string name = i.Expression.ToString();
            if (references.Contains(name.Split('.')[0]) && EnclosingType(i) is { } t)
                Native(name.Split('.')[0] + ".dll", name[(name.IndexOf('.') + 1)..], t, i, new SyntaxNode[] { i }, true, "library without source in this repository");
        }

        // What the C++ source of UpTools.dll offers has to match what the program asks for.
        var exported = Regex.Matches(string.Join('\n', UpToolsFiles()), @"(\w+)\s*\([^)]*\)\s*\{\s*#pragma\s+EXPORT").Select(m => m.Groups[1].Value).ToHashSet();
        var asked = _rows.Values.Where(r => r.Kind == "native" && r.Control == "UpTools.dll").Select(r => r.Handler).ToHashSet();
        if (exported.Count > 0)
        {
            foreach (string f in asked.Except(exported)) Warnings.Add("UpTools.dll does not export " + f + ", which the program asks for");
            foreach (string f in exported.Except(asked)) Warnings.Add("UpTools.dll exports " + f + ", which the program never asks for");
        }
    }

    private static bool Declares(TypeEntry? t, string method) => t != null && (t.Methods.Any(m => m.Identifier.Text == method) || Declares(t.Outer, method));

    /// <summary>The delegate a native function is stored in is used by a method that something outside its class calls. Doubtful cases count as called.</summary>
    private bool WrapperIsCalled(TypeEntry t, InvocationExpressionSyntax binding, ILookup<string, InvocationExpressionSyntax> calls)
    {
        if (binding.Parent is not AssignmentExpressionSyntax a) return true;
        string pointer = Names.Last(a.Left);
        var binder = binding.Ancestors().OfType<MemberDeclarationSyntax>().First();
        var users = t.Methods.Where(m => m != binder && m.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.Text == pointer)).ToList();
        // Methods of the class that call those methods use the function as well.
        for (int i = 0; i < users.Count; i++)
            users.AddRange(calls[users[i].Identifier.Text].Where(c => EnclosingType(c) == t).Select(c => c.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()).OfType<MethodDeclarationSyntax>()
                .Distinct().Where(m => m != binder && !users.Contains(m)).ToList());
        return users.Count == 0 || users.Any(m => calls[m.Identifier.Text].Any(c => EnclosingType(c) != t));
    }

    private static string LibraryName(string? dll) => dll == null ? "driver" : dll.Equals("uptools.dll", StringComparison.OrdinalIgnoreCase) ? "UpTools.dll" : dll;
    private IEnumerable<string> UpToolsFiles() => _repo.Files.Where(f => f.Key.StartsWith("UpTools/")).Select(f => f.Value);
    private string UpToolsSource() => Regex.Replace(string.Concat(UpToolsFiles()), @"\s+", " ");
}

public static class Names
{
    public static string Last(SyntaxNode n) => n switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        QualifiedNameSyntax q => q.Right.Identifier.Text,
        AliasQualifiedNameSyntax a => a.Name.Identifier.Text,
        SimpleNameSyntax s => s.Identifier.Text,
        ConditionalAccessExpressionSyntax c => Last(c.WhenNotNull),
        MemberBindingExpressionSyntax b => b.Name.Identifier.Text,
        InvocationExpressionSyntax i => Last(i.Expression),
        _ => n.ToString()
    };

    public static string Qualified(SyntaxNode node)
    {
        var parts = new Stack<string>();
        for (SyntaxNode? n = node; n != null; n = n.Parent)
        {
            if (n is BaseTypeDeclarationSyntax t) parts.Push(t.Identifier.Text + ((t as TypeDeclarationSyntax)?.TypeParameterList is { } tp ? "`" + tp.Parameters.Count : ""));
            else if (n is BaseNamespaceDeclarationSyntax ns) parts.Push(ns.Name.ToString());
        }
        return string.Join('.', parts);
    }
}
