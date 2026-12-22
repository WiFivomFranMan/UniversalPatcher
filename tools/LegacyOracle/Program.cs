using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UniversalPatcher;
using UniversalPatcher.Testing;

namespace LegacyOracle
{
    /// <summary>
    /// Opens synthetic images with the original application code and writes what it reports to JSON (tests/golden).
    ///
    /// Opening a file has side effects in the original: it creates missing -platform.xml files, adds lines to GM-V6.txt and
    /// updates cvn.mdb. So every case runs in a new process and in a temporary copy of the application folder, which is
    /// restored between the cases. Nothing is written to the data folder given with --data.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
            try
            {
                if (args.Length == 3 && args[0] == "--worker")
                    return Worker.Run(args[1], args[2]);
                return Coordinator.Run(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 2;
            }
        }
    }

    internal static class Coordinator
    {
        private const string Usage = "LegacyOracle --data <folder with XML and DB> --out <golden folder> [--only <part of case name>] [--jobs <n>] [--bins <folder>] [--list]";
        private const int TimeoutMs = 180000;       //A dialog in the original would wait forever

        public static int Run(string[] args)
        {
            string data = Option(args, "--data"), outDir = Option(args, "--out"), only = Option(args, "--only"), bins = Option(args, "--bins");
            if (data == null || (outDir == null && !args.Contains("--list")))
            {
                Console.Error.WriteLine(Usage);
                return 1;
            }
            string xml = Path.Combine(data, "XML");
            List<SyntheticBin.Case> cases = SyntheticBin.Cases(xml);
            if (args.Contains("--list"))
            {
                foreach (SyntheticBin.Case c in cases)
                    Console.WriteLine(c.Name);
                Console.WriteLine("No segment config: " + string.Join(" ", SyntheticBin.DetectOnly(xml).ToArray()));
                return 0;
            }
            bool all = only == null;
            if (!all)
                cases = cases.Where(c => c.Name.IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            int jobs = Option(args, "--jobs") == null ? Math.Min(8, Environment.ProcessorCount) : int.Parse(Option(args, "--jobs"));
            jobs = Math.Max(1, Math.Min(jobs, cases.Count));
            Directory.CreateDirectory(outDir);
            if (bins != null)
                Directory.CreateDirectory(bins);

            string temp = Path.Combine(Path.GetTempPath(), "LegacyOracle-" + Process.GetCurrentProcess().Id);
            Queue<SyntheticBin.Case> queue = new Queue<SyntheticBin.Case>(cases);
            SortedDictionary<string, string> hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
            List<string> failed = new List<string>();
            try
            {
                List<Thread> threads = new List<Thread>();
                for (int j = 0; j < jobs; j++)
                {
                    string dir = Path.Combine(temp, "app" + j);
                    Thread t = new Thread(() =>
                    {
                        AppFolder app = new AppFolder(data, dir);
                        while (true)
                        {
                            SyntheticBin.Case c;
                            lock (queue)
                            {
                                if (queue.Count == 0)
                                    return;
                                c = queue.Dequeue();
                            }
                            string hash = null, message;
                            try
                            {
                                message = RunCase(app, c, outDir, bins, out hash);
                            }
                            catch (Exception ex)
                            {
                                message = "FAILED: " + ex.Message;
                            }
                            lock (queue)
                            {
                                Console.WriteLine(c.Name + ": " + message);
                                if (hash == null)
                                    failed.Add(c.Name);
                                else
                                    hashes.Add(c.Name, hash + "  " + c.FileName);
                            }
                        }
                    });
                    t.Start();
                    threads.Add(t);
                }
                foreach (Thread t in threads)
                    t.Join();
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch (IOException ex) { Console.Error.WriteLine("Temporary folder left: " + ex.Message); }
            }
            if (failed.Count > 0)
            {
                Console.Error.WriteLine(failed.Count + " failed: " + string.Join(" ", failed.ToArray()));
                return 2;
            }
            if (all)
            {
                //The images are not stored. With this the user of the generator can check that it made the same ones.
                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, string> h in hashes)
                    sb.Append(h.Value).Append('\n');
                File.WriteAllText(Path.Combine(outDir, "inputs.sha256"), sb.ToString(), new UTF8Encoding(false));
            }
            Console.WriteLine(cases.Count + " cases OK");
            return 0;
        }

        private static string RunCase(AppFolder app, SyntheticBin.Case c, string outDir, string bins, out string hash)
        {
            hash = null;
            app.Restore();
            ProcessStartInfo si = new ProcessStartInfo(Path.Combine(app.Dir, "LegacyOracle.exe"), "--worker \"" + c.Name + "\" result.json");
            si.WorkingDirectory = app.Dir;
            si.UseShellExecute = false;
            si.CreateNoWindow = true;
            si.RedirectStandardError = true;
            using (Process p = Process.Start(si))
            {
                StringBuilder err = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                if (!p.WaitForExit(TimeoutMs))
                {
                    p.Kill();
                    throw new TimeoutException("no result in " + TimeoutMs / 1000 + " s, maybe a dialog is open");
                }
                p.WaitForExit();
                if (p.ExitCode != 0)
                    throw new Exception("exit code " + p.ExitCode + ": " + err);
            }
            string bin = Path.Combine(app.Dir, "bins", c.FileName);
            File.Copy(Path.Combine(app.Dir, "result.json"), Path.Combine(outDir, c.Name + ".json"), true);
            if (bins != null)
                File.Copy(bin, Path.Combine(bins, c.FileName), true);
            hash = Worker.Sha256(File.ReadAllBytes(bin));
            string changes = string.Join(", ", app.Changes().ToArray());
            return "ok" + (changes.Length > 0 ? ", the original changed " + changes : "");
        }

        private static string Option(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }

    /// <summary>Temporary copy of the application folder</summary>
    internal sealed class AppFolder
    {
        public readonly string Dir;
        private readonly string data;
        private readonly Dictionary<string, DateTime> pristine = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public AppFolder(string data, string dir)
        {
            this.data = Path.GetFullPath(data).TrimEnd('\\');
            Dir = dir;
            Directory.CreateDirectory(dir);
            foreach (string f in Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory))
                File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
            foreach (string f in Directory.GetFiles(Path.Combine(this.data, "XML"), "*.*", SearchOption.AllDirectories))
                CopyIn(f.Substring(this.data.Length + 1));
            CopyIn(@"DB\cvn.mdb");
        }

        private void CopyIn(string rel)
        {
            string to = Path.Combine(Dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(Path.Combine(data, rel), to, true);
            File.SetAttributes(to, FileAttributes.Normal);
            pristine[rel] = File.GetLastWriteTimeUtc(to);
        }

        public List<string> Changes()
        {
            List<string> l = new List<string>();
            foreach (string sub in new string[] { "XML", "DB" })
                foreach (string f in Directory.GetFiles(Path.Combine(Dir, sub), "*.*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(Dir.Length + 1);
                    DateTime t;
                    if (!pristine.TryGetValue(rel, out t) || t != File.GetLastWriteTimeUtc(f))
                        l.Add(rel);
                }
            l.AddRange(pristine.Keys.Where(rel => !File.Exists(Path.Combine(Dir, rel))));
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        public void Restore()
        {
            foreach (string rel in Changes())
                if (pristine.ContainsKey(rel))
                    CopyIn(rel);
                else
                    File.Delete(Path.Combine(Dir, rel));
            string bins = Path.Combine(Dir, "bins");
            if (Directory.Exists(bins))
                Directory.Delete(bins, true);
            File.Delete(Path.Combine(Dir, "result.json"));
        }
    }

    /// <summary>One case in the temporary folder, with the original code</summary>
    internal static class Worker
    {
        private static readonly StringBuilder log = new StringBuilder();
        private static bool capture;
        private static bool settingsError;

        public static int Run(string name, string resultFile)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string xml = Path.Combine(dir, "XML");
            SyntheticBin.Case c = SyntheticBin.Cases(xml).First(x => x.Name == name);
            string bin = Path.Combine(dir, "bins", c.FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(bin));
            File.WriteAllBytes(bin, SyntheticBin.Build(xml, c));

            Initialise();

            capture = true;
            PcmFile pcm = new PcmFile(bin, true, "", c.Image);
            capture = false;        //The property getters below log again what the constructor already logged

            Json j = new Json();
            j.Open("{");
            j.Value("file", c.FileName);
            j.Value("size", Get(() => pcm.buf.Length));
            //For a plain bin this is the hash of the file, which inputs.sha256 already has
            if (c.Extension != ".bin")
                j.Value("openedSha256", Get(() => Sha256(pcm.buf)));
            j.Value("configFile", Get(() => pcm.configFile));
            j.Value("os", Get(() => pcm.OS));
            j.Open("segments", "[");
            for (int i = 0; i < pcm.Segments.Count; i++)
                WriteSegment(j, pcm, i);
            j.Close("]");
            j.Open("fixed", "{");
            capture = true;
            j.Value("needFix", Get(() => pcm.FixCheckSums()));
            capture = false;
            j.Value("sha256", Get(() => Sha256(pcm.buf)));
            j.Close("}");
            if (pcm.Ols != null)
            {
                j.Open("maps", "[");
                foreach (string map in OlsText.Maps(pcm.Ols))
                    j.Item(map);
                j.Close("]");
            }
            j.Open("log", "[");
            foreach (string line in LogLines(dir))
                j.Item(line);
            j.Close("]");
            j.Close("}");
            File.WriteAllText(Path.Combine(dir, resultFile), j.ToString(), new UTF8Encoding(false));
            return 0;
        }

        private static void WriteSegment(Json j, PcmFile pcm, int i)
        {
            SegmentConfig s = pcm.Segments[i];
            //null when the original stopped before this segment: then the getters throw
            SegmentInfo info = pcm.segmentinfos == null ? null : pcm.segmentinfos[i];
            j.Open("{");
            j.Value("name", s.Name);
            j.Value("hidden", s.Hidden);
            j.Value("missing", s.Missing);
            j.Value("pn", Get(() => info.PN));
            j.Value("ver", Get(() => info.Ver));
            j.Value("segNr", Get(() => info.SegNr));
            j.Value("address", Get(() => info.Address));
            j.Value("swapAddress", Get(() => info.SwapAddress));
            j.Value("size", Get(() => info.Size));
            j.Value("swapSize", Get(() => info.SwapSize));
            j.Value("cs1", Get(() => info.CS1));
            j.Value("cs1Calc", Get(() => info.CS1Calc));
            j.Value("cs2", Get(() => info.CS2));
            j.Value("cs2Calc", Get(() => info.CS2Calc));
            //The comparison of PcmFile.GetInfo. null = no method or no stored checksum, so there is nothing to compare
            j.Value("cs1Ok", Get(() => s.Checksum1Method == Upatcher.CSMethod.None || pcm.segmentAddressDatas[i].CS1Address.Address == uint.MaxValue
                ? null : (object)(info.GetCS1() == info.GetCS1Calc())));
            j.Value("cs2Ok", Get(() => s.Checksum2Method == Upatcher.CSMethod.None || pcm.segmentAddressDatas[i].CS2Address.Address == uint.MaxValue
                ? null : (object)(info.GetCS2() == info.GetCS2Calc())));
            j.Value("cvn", Get(() => info.cvn));
            j.Value("stock", Get(() => info.Stock));
            j.Value("extraInfo", Get(() => info.ExtraInfo));
            //The CS1 getter returns the key status for the GM eeprom segment
            j.Value("eepromKey", Get(() => s.Eeprom ? info.CS1 : ""));
            j.Close("}");
        }

        /// <summary>Upatcher.Startup without windows, dialogs and saved user settings</summary>
        private static void Initialise()
        {
            //The debug build writes a lot of trace output
            Debug.Listeners.Clear();
            Trace.Listeners.Clear();
            Helpers.uPLogger.UpLogUpdated += (sender, e) =>
            {
                if (capture)
                    log.Append(e.LogText);
                else if (e.Bold)
                {
                    settingsError = true;
                    Console.Error.WriteLine(e.LogText);
                }
            };
            Upatcher.AppSettings = new UpatcherSettings();
            Upatcher.BadChkFileList = new List<StaticSegmentInfo>();
            Upatcher.parser = new MathParserTK.MathParser();
            Upatcher.savingMath = new SavingMath();
            Upatcher.LogReceivers = new List<System.Windows.Forms.RichTextBox>();
            Upatcher.tableSeeks = new List<TableSeek>();
            Upatcher.segmentSeeks = new List<SegmentSeek>();
            Upatcher.RedoLog = new List<ReDo>();
            XmlPaths.Rebuild();
            if (XmlPaths.RootDuplicates.Count > 0)
                throw new Exception("XML folder has old files in its root, the original would ask what to do");
            MethodInfo load = typeof(Upatcher).GetMethod("LoadSettingFiles", BindingFlags.NonPublic | BindingFlags.Static);
            load.Invoke(null, null);
            if (settingsError)
                throw new Exception("Settings were not loaded");
            //"stock" depends on this
            if (Upatcher.cvnDB.stockCvn == null || Upatcher.cvnDB.stockCvn.Rows.Count == 0 || Upatcher.cvnDB.refCvn == null || Upatcher.cvnDB.refCvn.Rows.Count == 0)
                throw new Exception("cvn.mdb was not loaded");
        }

        private static object Get(Func<object> getter)
        {
            try
            {
                return getter();
            }
            catch (Exception ex)
            {
                return "!" + ex.GetType().Name;
            }
        }

        private static List<string> LogLines(string dir)
        {
            string path = Regex.Escape(dir) + @"\\?(.*)";
            List<string> lines = log.ToString().Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();
            for (int i = 0; i < lines.Count; i++)
            {
                lines[i] = Regex.Replace(lines[i], path, m => "<app>/" + m.Groups[1].Value.Replace('\\', '/'), RegexOptions.IgnoreCase);
                //Some messages have the source line number of the original
                lines[i] = Regex.Replace(lines[i], @"\bline \d+:", "line #:");
            }
            return lines;
        }

        public static string Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")).ToArray());
        }
    }

    /// <summary>Minimal writer: fixed order, 2 spaces, LF, ASCII</summary>
    internal sealed class Json
    {
        private readonly StringBuilder sb = new StringBuilder();
        private int depth;
        private bool first = true;

        private void Next()
        {
            if (depth > 0)
                sb.Append(first ? "\n" : ",\n").Append(' ', 2 * depth);
            first = false;
        }

        public void Open(string bracket)
        {
            Next();
            sb.Append(bracket);
            depth++;
            first = true;
        }

        public void Open(string name, string bracket)
        {
            Next();
            sb.Append('"').Append(name).Append("\": ").Append(bracket);
            depth++;
            first = true;
        }

        public void Close(string bracket)
        {
            depth--;
            if (!first)
                sb.Append('\n').Append(' ', 2 * depth);
            sb.Append(bracket);
            first = false;
        }

        public void Value(string name, object value)
        {
            Next();
            sb.Append('"').Append(name).Append("\": ");
            Write(value);
        }

        public void Item(object value)
        {
            Next();
            Write(value);
        }

        private void Write(object value)
        {
            if (value == null)
                sb.Append("null");
            else if (value is bool)
                sb.Append((bool)value ? "true" : "false");
            else if (value is string)
            {
                sb.Append('"');
                foreach (char c in ((string)value).Replace("\r\n", "\n"))
                {
                    if (c == '"' || c == '\\')
                        sb.Append('\\').Append(c);
                    else if (c == '\n')
                        sb.Append("\\n");
                    else if (c < 32 || c > 126)
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else
                        sb.Append(c);
                }
                sb.Append('"');
            }
            else
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        public override string ToString() { return sb.ToString() + "\n"; }
    }
}
