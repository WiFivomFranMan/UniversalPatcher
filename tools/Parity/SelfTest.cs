using System.Text;

namespace Parity;

/// <summary>Runs the inventory and the checker on small in-memory projects: one clean case, then one broken case per rule.</summary>
public static class SelfTest
{
    private const string Project = """
        <Project><ItemGroup><Compile Include="frmDemo.cs" /><Compile Include="frmDemo.designer.cs" /><Compile Include="Engine.cs" /><Compile Include="PatcherFunctions.cs" /></ItemGroup></Project>
        """;
    private const string Designer = """
        namespace UniversalPatcher {
          partial class FrmDemo {
            private void InitializeComponent() {
              System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(FrmDemo));
              this.menuStrip1 = new System.Windows.Forms.MenuStrip();
              this.fileMenu = new System.Windows.Forms.ToolStripMenuItem();
              this.openMenu = new System.Windows.Forms.ToolStripMenuItem();
              this.groupBox1 = new System.Windows.Forms.GroupBox();
              this.chkOption = new System.Windows.Forms.CheckBox();
              this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { this.fileMenu });
              this.fileMenu.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { this.openMenu });
              this.fileMenu.Text = "&File";
              this.openMenu.Text = resources.GetString("openMenu.Text");
              this.openMenu.ShortcutKeys = ((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.O)));
              this.openMenu.Click += new System.EventHandler(this.openMenu_Click);
              this.groupBox1.Controls.Add(this.chkOption);
              this.groupBox1.Text = "Options";
              this.chkOption.Text = "Use it";
              this.Text = "Demo";
              this.Load += new System.EventHandler(this.FrmDemo_Load);
            }
          }
        }
        """;
    private const string Form = """
        using System; using System.Windows.Forms;
        namespace UniversalPatcher {
          public partial class FrmDemo : Form {
            public FrmDemo() { InitializeComponent(); }
            private void openMenu_Click(object sender, EventArgs e) { total += Count; Open("x"); }
            private void FrmDemo_Load(object sender, EventArgs e) {
              ToolStripMenuItem mi = new ToolStripMenuItem("Recent");
              mi.Click += Mi_Click;
              Button b = new Button { Text = "Go" };
              b.Click += (s, a) => Open("y");
              fileMenu.DropDownItems.Add("Export", null, (s, a) => Open("z"));
              logger.Updated += Logger_Updated;
            }
            private void Mi_Click(object sender, EventArgs e) { Open("r"); }
            private void Logger_Updated(object sender, EventArgs e) { }
            private void Open(string f) { using (Form d = new Form()) { d.Text = "Pick"; d.ShowDialog(); } }
          }
        }
        """;
    private const string Engine = """
        namespace UniversalPatcher {
          public class Engine { public event System.EventHandler Updated; public int Run() { return Count + 1; } }
          public class UpatcherSettings { public bool DebugOn { get; set; } }
          public class Native {
            [DllImport("KERNEL32", SetLastError = true)] private static extern IntPtr LoadLibrary(string file);
            [DllImport("kernel32.dll")] private static extern IntPtr GetProcAddress(IntPtr module, string name);
            [DllImport("user32.dll")] private static extern int Unused(int n);
            public Native() { IntPtr m = LoadLibrary("uptools.dll"); search = Bind(GetProcAddress(m, "CheckSumSearch")); }
          }
        }
        """;
    private const string Cpp = "bool CheckSumSearch(int from)\n{\n#pragma EXPORT\n  return from > 1;\n}\n";
    private const string Startup = """
        public class Upatcher {
          public static void Startup(string[] args) { if (args[0].ToLower().Contains("tourist")) { Mode = 0; } }
        }
        """;
    private const string Resx = """<root><data name="openMenu.Text"><value>&amp;Open bin...</value></data></root>""";

    private const string Open = "action:FrmDemo.openMenu.Click";
    private const string NewCodeText = """
        namespace Up.App {
          public class MainViewModel {
            [RelayCommand] private void Open() { Load(Pick()); }
            private void Load(string s) { Files.Add(s); }
          }
        }
        """;
    private const string View = """
        <Window xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Menu><MenuItem Header="File"><MenuItem Header="Open" Command="{Binding OpenCommand}" /><MenuItem Header="-" /></MenuItem></Menu>
        </Window>
        """;
    private const string TestCode = """
        public class OpenTests {
          [Fact, Trait("Parity", "action:FrmDemo.openMenu.Click")]
          public void Opens() { var vm = new MainViewModel(); vm.Run(); Assert.Single(vm.Files); }
        }
        """;
    private const string Rules = "milestone,match,area\nM0,group:FrmDemo,Demo\nM1,engine:*,Engine\nM1,setting:*,Settings\nM1,cli:*,Command line\nM1,native:*,Native code\n";

    private static Repo Fixture(Action<Repo>? change = null, Action<List<Row>>? ledger = null)
    {
        Repo Make()
        {
            var r = new Repo();
            r.Files[Repo.LegacyProject] = Project;
            r.Files["Source/frmDemo.cs"] = Form;
            r.Files["Source/frmDemo.Designer.cs"] = Designer;       // case differs from the project on purpose
            r.Files["Source/frmDemo.resx"] = Resx;
            r.Files["Source/Engine.cs"] = Engine;
            r.Files["Source/PatcherFunctions.cs"] = Startup;
            r.Files["UpTools/Search.cpp"] = Cpp;
            r.Files["src/App/MainViewModel.cs"] = NewCodeText;
            r.Files["src/App/MainWindow.axaml"] = View;
            r.Files["tests/OpenTests.cs"] = TestCode;
            r.Files[Repo.MilestoneFile] = Rules;
            return r;
        }
        var clean = Make();
        clean.Resolve();
        var rows = Inventory.Build(clean).rows;
        Row open = rows.Single(x => x.Id == Open);
        open.Status = "done"; open.Impl = "MainViewModel.Open"; open.Test = "OpenTests.Opens"; open.Verified = open.Hash;
        ledger?.Invoke(rows);
        var repo = Make();
        foreach (var g in rows.GroupBy(r => r.Group))
            repo.Files[Repo.LedgerDir + g.Key + ".csv"] = Ledger.Render(g);
        change?.Invoke(repo);
        repo.Resolve();
        return repo;
    }

    public static int Run()
    {
        int failed = 0, passed = 0;
        void Report(string name, bool ok, string detail)
        {
            Console.WriteLine((ok ? "pass  " : "FAIL  ") + name + (ok ? "" : "  -> " + detail));
            if (ok) passed++; else failed++;
        }
        List<Finding> Check(Repo r) { var (rows, info) = Inventory.Build(r); return Checker.Run(r, rows, info.Members).Failures; }
        void Expect(string code, string name, Action<Repo>? change = null, Action<List<Row>>? ledger = null)
        {
            var codes = Check(Fixture(change, ledger)).Select(f => f.Code).Distinct().OrderBy(x => x).ToList();
            Report(code + " " + name, codes.SequenceEqual(new[] { code }), "got " + (codes.Count == 0 ? "no failure" : string.Join(",", codes)));
        }
        void Accept(string name, Action<Repo>? change = null, Action<List<Row>>? ledger = null)
        {
            var f = Check(Fixture(change, ledger));
            Report("ok  " + name, f.Count == 0, string.Join(" | ", f));
        }
        void Src(Repo r, string body) => r.Files["src/App/Extra.cs"] = "using System;\nnamespace Up.App { public class Extra {\n" + body + "\n} }";
        void Xaml(Repo r, string body) => r.Files["src/App/Extra.axaml"] = "<Window xmlns=\"https://github.com/avaloniaui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" + body + "</Window>";
        // A shared file as the new build compiles it, with the given lines in the body of Run().
        void Shared(Repo r, string body)
        {
            r.Files["src/Core/Core.csproj"] = "<Project><PropertyGroup><DefineConstants>$(DefineConstants);CROSSPLATFORM</DefineConstants></PropertyGroup><ItemGroup><Compile Include=\"../../Source/Engine.cs\" /></ItemGroup></Project>";
            r.Files["Source/Engine.cs"] = Engine.Replace("return Count + 1;", "\n" + body + "\n");
        }
        void Test(Repo r, string body, string helper = "") => r.Files["tests/OpenTests.cs"] = "public class OpenTests { [Fact, Trait(\"Parity\", \"" + Open + "\")] public void Opens() { " + body + " } " + helper + " }";
        void Item(List<Row> rows, Action<Row> edit, string id = Open) => edit(rows.Single(x => x.Id == id));

        // The inventory sees every way features are wired.
        var inv = Inventory.Build(Fixture()).rows.ToDictionary(r => r.Id);
        void Has(string id, Func<Row, bool> test) => Report("inventory " + id, inv.TryGetValue(id, out Row? r) && test(r), inv.ContainsKey(id) ? string.Join("|", inv[id].ToFields()) : "missing");
        Has(Open, r => r.Text == "Open bin... [Ctrl+O]" && r.Path == "File > Open bin..." && r.Handler == "openMenu_Click");
        Has("action:FrmDemo.this.Load", r => r.Path == "Demo");
        Has("action:FrmDemo.mi.Click", r => r.Text == "Recent");
        Has("action:FrmDemo.FrmDemo_Load().b.Click>lambda", r => r.Text == "Go");
        Has("action:FrmDemo.FrmDemo_Load().item(Export).Click>lambda", r => r.Text == "Export");
        Has("event:FrmDemo.logger.Updated", r => r.Handler == "Logger_Updated");
        Has("control:FrmDemo.chkOption", r => r.Path == "Options" && r.Text == "Use it");
        Has("form:FrmDemo", r => r.Text == "Demo");
        Has("form:FrmDemo.Open()/dialog", r => r.Text == "Pick");
        Has("method:FrmDemo.Open(string)", r => r.Lines == "1");
        Has("engine:UniversalPatcher.Engine", _ => true);
        Has("setting:DebugOn", r => r.Text == "bool");
        Has("cli:arg0/tourist", _ => true);
        Has("native:UpTools.dll/CheckSumSearch>Native", r => r.Event == "" && r.Handler == "CheckSumSearch");
        Has("native:kernel32.dll/LoadLibrary>Native", r => r.Event == "" && r.Control == "kernel32.dll");
        Has("native:user32.dll/Unused>Native", r => r.Event == Inventory.NeverCalled);
        string NativeHash(string cpp) => Inventory.Build(Fixture(r => r.Files["UpTools/Search.cpp"] = cpp)).rows.Single(r => r.Id == "native:UpTools.dll/CheckSumSearch>Native").Hash;
        Report("a change in the C++ source shows", NativeHash(Cpp) != NativeHash(Cpp.Replace("> 1", "> 2")), "same hash");
        Report("inventory ignores arithmetic +=", !inv.Keys.Any(k => k.Contains("total")), "total += Count was taken for an event");
        var shifted = Fixture(r => r.Files["Source/frmDemo.cs"] = "\n\n// moved\n" + Form.Replace("\n", "\r\n"));
        Report("ids and hashes ignore line numbers, comments and line endings",
            Inventory.Build(shifted).rows.Select(r => r.Id + r.Hash).SequenceEqual(inv.Values.OrderBy(r => r.Id, StringComparer.Ordinal).Select(r => r.Id + r.Hash)), "changed");
        var merged = Ledger.Merge(Fixture(), Inventory.Build(Fixture()).rows);
        Report("inventory keeps recorded work", merged.files[Repo.LedgerDir + "FrmDemo.csv"].Contains("MainViewModel.Open") && merged.added.Count == 0 && merged.gone.Count == 0, "lost");

        // Clean cases.
        Accept("clean project");
        Accept("no src/ and tests/ yet", r => { foreach (string k in r.Files.Keys.Where(k => k.StartsWith("src/") || k.StartsWith("tests/")).ToList()) r.Files.Remove(k); }, l => Item(l, x => { x.Status = "todo"; x.Impl = x.Test = x.Verified = ""; }));
        Accept("partial, blocked and dropped with explanations", null, l =>
        {
            Item(l, x => { x.Status = "partial"; x.Notes = "recent files menu is missing"; });
            Item(l, x => { x.Status = "blocked"; x.Notes = "waits for the vendor driver"; }, "cli:arg0/tourist");
            Item(l, x => { x.Status = "dropped"; x.Notes = "replaced by the theme setting"; x.ApprovedBy = "owner"; }, "setting:DebugOn");
        });
        Accept("legacy code linked into src/ counts and is not scanned for stubs", r =>
        {
            r.Files["src/Core/Core.csproj"] = "<Project><ItemGroup><Compile Include=\"../../Source/Engine.cs\" /></ItemGroup></Project>";
            r.Files["Source/Engine.cs"] = Engine.Replace("return Count + 1;", "/* TODO */ return Count + 1;");
            r.Files["tests/EngineTests.cs"] = "public class EngineTests { [Fact, Trait(\"Parity\", \"engine:UniversalPatcher.Engine\")] public void Runs() => Verify(new Engine().Run()); private void Verify(int n) { Assert.Equal(2, n); } }";
        }, l => Item(l, x => { x.Status = "done"; x.Impl = "UniversalPatcher.Engine"; x.Test = "EngineTests.Runs"; }, "engine:UniversalPatcher.Engine"));
        Accept("written-down exception", r => { Src(r, "/// <summary>Replaces the $file placeholder.</summary>\npublic int A() { return B(); }"); r.Files[Repo.AllowFile] = "file,code,contains,reason\nsrc/App/Extra.cs,C02,$file placeholder,describes a text token in the flash command line\n"; });
        Accept("override with a fixed value, written down", r =>
        {
            Src(r, "public override bool CanSeek() => false;");
            r.Files[Repo.AllowFile] = "file,code,contains,reason\nsrc/App/Extra.cs,C11,override bool CanSeek,the base class asks for this and the stream cannot seek\n";
        });
        Accept("real work next to texts, guards and fixed values", r => Src(r, """
            [RelayCommand] private void Save() { if (busy) return; Write(name); Status = $"Saved {name}"; }
            [RelayCommand] private void Describe() { Status = "Size: " + Measure(name); }
            [RelayCommand] private void Pick() { if (!Ask()) return; }
            public bool Has(string s) { if (s == null) return false; return names.Contains(s); }
            public void Extract(Stream target) { target.Write(content, 0, content.Length); }
            public AppBuilder Make() => AppBuilder.Configure<App>().LogToTrace();
            public void ShowError(string text) { Status = "Error: " + text; }
            """));
        Accept("catch blocks that report, or expect one particular error", r => Src(r, """
            public bool A() { try { B(); return C(); } catch (UnauthorizedAccessException) { return false; } }
            public void D() { try { B(); } catch (Exception ex) { Status = ex.Message; } }
            public async Task E() { try { await B(); } catch (OperationCanceledException) { } }
            """));
        Accept("test that reaches the code through a helper", r => Test(r, "Check();", "private void Check() { Assert.Single(new MainViewModel().Files); }"));
        Accept("test that reaches the code indirectly, with an explanation", r => Test(r, "Assert.True(Click(\"Open\"));"),
            l => Item(l, x => x.Notes = "Test: clicks the menu entry in a real window"));
        Accept("property made from a field", r => { Src(r, "[ObservableProperty] private bool showSize = true;"); Test(r, "Assert.True(new Extra().ShowSize);"); }, l => Item(l, x => x.Impl = "Extra.ShowSize"));
        Accept("shared file: what the original does itself, and a replacement", r => Shared(r, """
            if (args == null) { return 0; }
            try { Step(); } catch { }
            #if CROSSPLATFORM
            HostServices.Ask(1);
            #else
            Legacy.Ask(1);
            #endif
            return Count + 1;
            """));
        Accept("shared file: gap with an exception that names an open item", r =>
        {
            Shared(r, "#if CROSSPLATFORM\nthrow new PlatformNotSupportedException(\"needs the driver\");\n#else\nreturn Count + 1;\n#endif");
            r.Files[Repo.AllowFile] = "file,code,contains,reason,item\nSource/Engine.cs,X01,needs the driver,the driver is not ported yet,setting:DebugOn\n";
        });

        // One broken case per rule.
        Expect("P01", "source file listed in the original project is gone", r => { r.Files[Repo.LegacyProject] = Project.Replace("<Compile Include=\"Engine.cs\" />", "<Compile Include=\"Engine.cs\" /><Compile Include=\"Lost.cs\" />"); });
        Expect("D01", "new feature in the original", r => r.Files["Source/PatcherFunctions.cs"] = Startup.Replace("Mode = 0; }", "Mode = 0; } if (args[0].Contains(\"expert\")) { Mode = 3; }"));
        Expect("D02", "feature vanished from the original", r => r.Files["Source/PatcherFunctions.cs"] = Startup.Replace("if (args[0].ToLower().Contains(\"tourist\")) { Mode = 0; }", ""));
        Expect("D03", "duplicate ledger item", r => r.Files[Repo.LedgerDir + "zz.csv"] = r.Files[Repo.LedgerDir + "_settings.csv"]);
        Expect("D04", "unknown status", null, l => Item(l, x => x.Status = "finished"));
        Expect("M01", "item without a milestone", r => r.Files[Repo.MilestoneFile] = Rules.Replace("M1,cli:*,Command line\n", ""));
        Expect("M02", "catch-all milestone rule", r => r.Files[Repo.MilestoneFile] = Rules + "M8,*,Rest\n");
        Expect("S01", "done without impl", null, l => Item(l, x => x.Impl = ""));
        Expect("S02", "impl does not exist", null, l => Item(l, x => x.Impl = "MainViewModel.Missing"));
        Expect("S02", "property that nothing makes from the field", r => Src(r, "private bool showSize = true;"), l => Item(l, x => x.Impl = "Extra.ShowSize"));
        Expect("S03", "impl returns a constant", r => { Src(r, "public void LogCount() { Logger(\"0\"); }"); Test(r, "Assert.Single(new Extra().Files);"); }, l => Item(l, x => x.Impl = "Extra.LogCount"));
        Expect("S04", "done without test", null, l => Item(l, x => x.Test = ""));
        Expect("S05", "test does not exist", null, l => Item(l, x => x.Test = "OpenTests.Missing"));
        Expect("S06", "test not marked with the id", r => r.Files["tests/OpenTests.cs"] = TestCode.Replace(", Trait(\"Parity\", \"action:FrmDemo.openMenu.Click\")", ""));
        Expect("S07", "skipped test", r => r.Files["tests/OpenTests.cs"] = TestCode.Replace("[Fact,", "[Fact(Skip = \"later\"),"));
        Expect("S08", "test asserts nothing useful", r => r.Files["tests/OpenTests.cs"] = TestCode.Replace("Assert.Single(vm.Files)", "Assert.True(true)"));
        Expect("S08", "test that only looks at itself", r => r.Files["tests/OpenTests.cs"] = TestCode.Replace("Assert.Single(vm.Files)", "Assert.NotNull(this)"));
        Expect("S09", "original changed after verification", r => r.Files["Source/frmDemo.cs"] = Form.Replace("Open(\"x\")", "Open(\"x2\")"));
        Expect("S10", "partial without impl", null, l => Item(l, x => { x.Status = "partial"; x.Impl = ""; x.Notes = "recent files menu is missing"; }));
        Expect("S11", "partial without explanation", null, l => Item(l, x => { x.Status = "partial"; x.Notes = "wip"; }));
        Expect("S12", "blocked without reason", null, l => Item(l, x => x.Status = "blocked", "setting:DebugOn"));
        Expect("S13", "dropped without approval", null, l => Item(l, x => { x.Status = "dropped"; x.Notes = "nobody uses this one"; }, "setting:DebugOn"));
        Expect("S14", "test marked with an unknown id", r => r.Files["tests/More.cs"] = "public class More { [Fact, Trait(\"Parity\", \"action:Nope\")] public void A() { Assert.NotNull(this); } }");
        Expect("S15", "form done while its items are open", r => r.Files["tests/More.cs"] = "public class More { [Fact, Trait(\"Parity\", \"form:FrmDemo\")] public void A() { Assert.NotNull(new MainViewModel()); } }",
            l => Item(l, x => { x.Status = "done"; x.Impl = "MainViewModel"; x.Test = "More.A"; x.Verified = x.Hash; }, "form:FrmDemo"));
        Expect("S17", "method compiled out of the new build", r =>
        {
            r.Files["src/Core/Core.csproj"] = "<Project><PropertyGroup><DefineConstants>$(DefineConstants);CROSSPLATFORM</DefineConstants><LegacySource>../../Source/</LegacySource></PropertyGroup><ItemGroup><Compile Include=\"$(LegacySource)Engine.cs\" /></ItemGroup></Project>";
            r.Files["Source/Engine.cs"] = Engine.Replace("public int Run()", "\n#if !CROSSPLATFORM\npublic int Print() { return 2 + 2; }\n#endif\npublic int Run()");
            r.Files["tests/EngineTests.cs"] = "public class EngineTests { [Fact, Trait(\"Parity\", \"engine:UniversalPatcher.Engine\")] public void Runs() { Assert.Equal(2, new Engine().Run()); } }";
        }, l => Item(l, x => { x.Status = "done"; x.Impl = "UniversalPatcher.Engine"; x.Test = "EngineTests.Runs"; }, "engine:UniversalPatcher.Engine"));
        Expect("S18", "test of something else", r => Test(r, "Assert.Equal(4, new Calculator().Add(2, 2));"));
        Expect("S18", "only another test in the class uses the code", r => Test(r, "Assert.Equal(4, Add(2, 2));", "[Fact] public void Other() { Assert.Single(new MainViewModel().Files); }"));
        Expect("S18", "the test has a function of the same name", r => Test(r, "Assert.True(Open());", "private bool Open() => Add(2, 2) == 4;"));
        Expect("S19", "window item done with engine code only", r =>
        {
            r.Files["src/Core/Extra.cs"] = "namespace Up.Core { public class Extra { public int A() { return B(); } } }";
            Test(r, "Assert.Equal(4, new Extra().A());");
        }, l => Item(l, x => x.Impl = "Extra.A"));
        Expect("C01", "NotImplementedException", r => Src(r, "public int A() { if (B()) return C(); throw new NotImplementedException(); }"));
        Expect("C02", "marker in a comment", r => Src(r, "// TODO finish\npublic int A() { return B(); }"));
        Expect("C02", "marker in a string", r => Src(r, "public string A() { return Join(\"Coming soon\"); }"));
        Expect("C02", "marker in a view", r => Xaml(r, "<TextBlock Text=\"Not implemented yet\" />"));
        Expect("C03", "empty command", r => Src(r, "[RelayCommand] private void Save() { }"));
        Expect("C03", "command that only returns", r => Src(r, "[RelayCommand] private Task SaveAsync() => Task.CompletedTask;"));
        Expect("C03", "empty lambda handler", r => Src(r, "public void A() { button.Click += (s, e) => { }; }"));
        Expect("C04", "command that only shows a message", r => Src(r, "[RelayCommand] private void Save() { Logger(\"Saving\"); }"));
        Expect("C04", "command that only sets a text with a name in it", r => Src(r, "[RelayCommand] private void Save() { Status = $\"Saved {name}\"; }"));
        Expect("C04", "command that only joins a text", r => Src(r, "[RelayCommand] private void Save() { Status = \"Saved \" + Path.GetFileName(name); }"));
        Expect("C04", "guard and a text", r => Src(r, "private void OnSave(object s, EventArgs e) { if (busy) return; Status = \"Saved\"; }"));
        Expect("C03", "command that only throws", r => Src(r, "[RelayCommand] private void Save() { throw new InvalidOperationException(); }"));
        Expect("C03", "command that is only a guard", r => Src(r, "[RelayCommand] private void Save() { if (HasFile) return; }"));
        Expect("C03", "guards and a throw", r => Src(r, "[RelayCommand] private void Save() { if (busy) { return; } else if (!HasFile) throw new InvalidOperationException(); }"));
        Expect("C05", "catch that only returns", r => Src(r, "public void A() { try { B(); } catch (Exception) { return; } }"));
        Expect("C05", "catch that turns every error into a value", r => Src(r, "public bool A() { try { return B(); } catch { return false; } }"));
        Expect("C05", "catch that only continues", r => Src(r, "public void A() { foreach (var f in B()) { try { C(f); } catch (Exception ex) { Debug.WriteLine(ex); continue; } } }"));
        Expect("C05", "empty catch", r => Src(r, "public void A() { try { B(); } catch { } }"));
        Expect("C06", "menu item without command", r => Xaml(r, "<Menu><MenuItem Header=\"Save\" /></Menu>"));
        Expect("C06", "button without command", r => Xaml(r, "<Button Content=\"Fix\" />"));
        Expect("C07", "button permanently disabled", r => Xaml(r, "<Button Content=\"Fix\" Command=\"{Binding FixCommand}\" IsEnabled=\"False\" />"));
        Expect("C08", "stale exception", r => r.Files[Repo.AllowFile] = "file,code,contains,reason\nsrc/App/Gone.cs,C02,something,was needed in an earlier version\n");
        Expect("C09", "empty method", r => Src(r, "public void DoEvents() { }"));

        foreach (string body in new[] { "bool A() { return true; }", "int A() => 0;", "string A() => \"P01\";", "object A() { return null; }", "List<int> A() => new List<int>();", "Task<bool> A() => Task.FromResult(false);", "int A() { if (n > 3) return 1; return 0; }", "void A() { throw new InvalidOperationException(); }", "bool A => false;" })
            Expect("C11", "fixed result: " + body, r => Src(r, "public " + body));
        Expect("C12", "code that never runs", r => Src(r, "public int A() { return B(); C(); return D(); }"));
        Expect("X01", "shared file: new build returns before the original's code", r => Shared(r, "#if CROSSPLATFORM\nreturn 0;\n#endif\nreturn Count + 1;"));
        Expect("X01", "shared file: new build gives up", r => Shared(r, "#if CROSSPLATFORM\nthrow new PlatformNotSupportedException();\n#else\nreturn Count + 1;\n#endif"));
        Expect("X01", "shared file: lines left out without a replacement", r => Shared(r, "int n = 1;\n#if !CROSSPLATFORM\nn += Count();\n#endif\nreturn n + 1;"));
        Expect("C08", "exception for an item that is finished", r =>
        {
            Shared(r, "#if CROSSPLATFORM\nthrow new PlatformNotSupportedException(\"needs the driver\");\n#else\nreturn Count + 1;\n#endif");
            r.Files[Repo.AllowFile] = "file,code,contains,reason,item\nSource/Engine.cs,X01,needs the driver,the driver is not ported yet," + Open + "\n";
        });
        Expect("C10", "feature given up on some platforms", r => Src(r, "public int A() { if (B()) throw new PlatformNotSupportedException(\"Windows only\"); return C(); }"));

        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
