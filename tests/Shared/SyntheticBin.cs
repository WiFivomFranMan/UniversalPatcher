using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

//This file is also compiled as C# 7.3, which has no nullable annotations
#pragma warning disable 8600, 8601, 8602, 8603, 8604, 8618, 8625, 8632

namespace UniversalPatcher.Testing
{
    /// <summary>
    /// Deterministic generator of synthetic PCM images. No real calibration data is used or needed.
    ///
    /// An image is built from the app's own configuration: XML\Common\autodetect.xml gives the size and the
    /// constants that make autodetect choose a platform, and the platform's segment config gives pointers,
    /// header fields and checksum definitions. Pointers get sane in-range regions, header fields get plausible
    /// values and stored checksums are calculated with the implementations in this file, which are independent of
    /// both the original application and the port.
    ///
    /// The same source compiles as C# 7.3 on .NET Framework 4.x and on current .NET. It must stay deterministic:
    /// no System.Random, no culture dependent formatting, no dictionary-order dependence, no clock.
    /// Changing anything here changes tests/golden, so regenerate it (tools/LegacyOracle/README.md).
    /// </summary>
    public static class SyntheticBin
    {
        public sealed class Case
        {
            public string Name;         //Unique, also the bin and golden file name without extension
            public string Platform;     //xml name in autodetect.xml without extension, "" = not built from a config
            public string Variant;
            public string Extension = ".bin";
            public string Packing = "none";     //How the image is packed, see SyntheticPackage
            public string With = "";    //Case name of a second image in the same file
            public int Image;           //Which image of the file to open
            public string FileName { get { return Name + Extension; } }
            public override string ToString() { return Name; }
        }

        //Images whose autodetect rules do not define the size, or allow one which is too small for the segments
        private static readonly string[] SizeHints =
        {
            "e37=1C0000", "e83a=200000", "e83b=400000", "ngc3=100000", "tcm265=280000", "t76=200000",
            "gm-os-typep06=40000", "e90-e99=800000", "e01=800000", "e46=800000", "e69=200000", "e69-op=200000", "t93=600000"
        };

        /// <summary>All test cases, in a stable order. Platforms without a segment config are left out (see DetectOnly).</summary>
        public static List<Case> Cases(string xmlRoot)
        {
            Files files = new Files(xmlRoot);
            List<Case> cases = new List<Case>();
            foreach (string p in Platforms(files))
            {
                if (files.Find(p + ".xml") == null)
                    continue;
                Add(cases, p, "good");
                Add(cases, p, "badsum");
            }
            Add(cases, "p01-p59", "1mb");           //P59 size
            Add(cases, "p01-p59", "stock");         //PN/ver/CVN from cvn.mdb: all possible stock results
            Add(cases, "e38", "stock");
            Add(cases, "e38", "noeeprom");          //Searched segment not found
            Add(cases, "e40", "noeeprom");
            Add(cases, "e39", "noseek");            //Checksum signature not found: a "missing" segment
            Add(cases, "v6-96-97", "512k");
            Add(cases, "v6-98-05", "txt");          //Checksum address from GM-V6.txt
            Add(cases, "v6-98-05", "unknownos");    //OS not in GM-V6.txt
            foreach (string p in new string[] { "p01-p59", "e38", "e40", "v6-98-05", "ngc3", "e83a", "e83b" })
                Add(cases, p, "truncated");
            Add(cases, "p01-p59", "oddsize");
            Add(cases, "e40", "multimatch");        //Rules of e40 and p01-p59 both match
            foreach (string v in new string[] { "random-512k", "ff-1m", "zero-2m", "tiny-16b", "empty" })
                cases.Add(new Case { Name = "unknown-" + v, Platform = "", Variant = v });

            //Other file formats. The images inside are those of the cases above.
            AddPacked(cases, "cal-p04", ".cal", "cal:0", "v6-98-05-txt");               //Every layout of the image in a .cal
            AddPacked(cases, "cal-p01", ".cal", "cal:vinblock", "p01-p59-good");
            AddPacked(cases, "cal-p59", ".cal", "cal:vinblock", "p01-p59-1mb");
            AddPacked(cases, "cal-e38", ".cal", "cal:10000", "e38-good");
            AddPacked(cases, "cal-t87a", ".cal", "cal:30000", "t43-good");              //A 2 MB image, as in T87A files
            AddPacked(cases, "cal-e92", ".cal", "cal:40000", "e92-good");
            AddPacked(cases, "cal-renamed", ".cal", "none", "p01-p59-good");            //A plain bin with this extension
            AddPacked(cases, "tun-one", ".tun", "tun", "p01-p59-badsum");
            AddPacked(cases, "tun-ecm", ".tun", "tun", "e55-good", "p01-p59-good", 0);  //2 MB + 512 KB
            AddPacked(cases, "tun-tcm", ".tun", "tun", "e55-good", "p01-p59-good", 1);
            AddPacked(cases, "tun-nometa", ".tun", "tun-nometa", "p01-p59-good");       //Not a valid file: only a message
            AddPacked(cases, "phz-one", ".phz", "phz", "p01-p59-good");
            AddPacked(cases, "phz-two", ".phz", "phz", "p01-p59-good", "t42-good", 0);  //Nobody to ask: the first one
            AddPacked(cases, "phz-badhash", ".phz", "phz-badhash", "p01-p59-good");
            AddPacked(cases, "ols-old", ".ols", "ols-old", "p01-p59-good", "p01-p59-badsum", 0);
            AddPacked(cases, "ols-old-second", ".ols", "ols-old", "p01-p59-good", "p01-p59-badsum", 1);
            AddPacked(cases, "ols-segmented", ".ols", "ols-segmented", "e38-good", "p01-p59-good", 0);
            AddPacked(cases, "ols-segmented-second", ".ols", "ols-segmented", "e38-good", "p01-p59-good", 1);
            AddPacked(cases, "ols-noimage", ".ols", "ols-empty", "p01-p59-good");
            AddPacked(cases, "kp-mappack", ".kp", "ols-empty", "p01-p59-good");         //Has no image, the message says what to do
            return cases;
        }

        /// <summary>Names in autodetect.xml which have no segment config, so no image can be built for them</summary>
        public static List<string> DetectOnly(string xmlRoot)
        {
            Files files = new Files(xmlRoot);
            return Platforms(files).Where(p => files.Find(p + ".xml") == null).ToList();
        }

        /// <summary>The file of a case: the image, packed in the format of the case</summary>
        public static byte[] Build(string xmlRoot, Case c)
        {
            List<byte[]> images = new List<byte[]> { BuildImage(xmlRoot, c) };
            if (c.With.Length > 0)
                images.Add(BuildImage(xmlRoot, Cases(xmlRoot).First(x => x.Name == c.With)));
            return SyntheticPackage.Pack(c.Packing, images);
        }

        private static byte[] BuildImage(string xmlRoot, Case c)
        {
            if (c.Platform.Length == 0)
                return BuildUnknown(c.Variant);
            Files files = new Files(xmlRoot);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                Builder b = new Builder(files, c.Platform, c.Variant, attempt);
                b.Run();
                if (b.RulesMatch())
                    return b.Finish();
            }
            throw new InvalidOperationException("Cannot satisfy the autodetect rules of " + c.Platform);
        }

        private static void Add(List<Case> cases, string platform, string variant)
        {
            cases.Add(new Case { Name = platform.Replace("$", "mask-") + "-" + variant, Platform = platform, Variant = variant });
        }

        private static void AddPacked(List<Case> cases, string name, string extension, string packing, string image, string with = "", int open = 0)
        {
            Case source = cases.First(c => c.Name == image);
            cases.Add(new Case { Name = name, Platform = source.Platform, Variant = source.Variant, Extension = extension, Packing = packing, With = with, Image = open });
        }

        private static List<string> Platforms(Files files)
        {
            List<string> names = new List<string>();
            foreach (Rule r in files.Rules)
                if (!names.Contains(r.Platform))
                    names.Add(r.Platform);
            return names;
        }

        private static byte[] BuildUnknown(string variant)
        {
            Prng rnd = new Prng("unknown-" + variant);
            switch (variant)
            {
                case "random-512k": return rnd.Bytes(0x80000);
                case "ff-1m": return Enumerable.Repeat((byte)0xFF, 0x100000).ToArray();
                case "zero-2m": return new byte[0x200000];
                case "tiny-16b": return rnd.Bytes(16);
                case "empty": return new byte[0];
                default: throw new ArgumentException(variant);
            }
        }

        //---------------------------------------------------------------- small helpers

        private static uint Hex(string s)
        {
            return uint.Parse(s.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        private static bool TryHex(string s, out uint v)
        {
            return uint.TryParse(s.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
        }

        /// <summary>SplitMix64, seeded from a string with FNV-1a</summary>
        private sealed class Prng
        {
            private ulong state;
            public Prng(string seed)
            {
                state = 14695981039346656037UL;
                foreach (char c in seed)
                    state = unchecked((state ^ c) * 1099511628211UL);
            }
            public ulong Next()
            {
                unchecked
                {
                    state += 0x9E3779B97F4A7C15UL;
                    ulong z = state;
                    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                    z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                    return z ^ (z >> 31);
                }
            }
            public uint Below(uint n) { return (uint)(Next() % n); }
            public byte[] Bytes(int n)
            {
                byte[] b = new byte[n];
                for (int i = 0; i < n; i += 8)
                {
                    ulong v = Next();
                    for (int j = 0; j < 8 && i + j < n; j++)
                        b[i + j] = (byte)(v >> (8 * j));
                }
                return b;
            }
            public string Text(int n, string alphabet)
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < n; i++)
                    sb.Append(alphabet[(int)Below((uint)alphabet.Length)]);
                return sb.ToString();
            }
        }

        private sealed class Rule
        {
            public string Platform, Logic, Address, Compare, HexData;
            public int Group;
            public ulong Data;
        }

        private sealed class Seg
        {
            public string Name, Addresses, CS1Address, CS2Address, CS1Blocks, CS2Blocks, PN, Ver, SegNr, ExtraInfo, CheckWords, SearchAddresses, SearchFor;
            public int Method1, Method2, Comp1, Comp2, Cvn;
            public bool Swap1, Swap2, Eeprom;
            //Resolved while building:
            public int Index;
            public List<Range> Blocks = new List<Range>();
            public List<Range> Sum1 = new List<Range>(), Sum2 = new List<Range>(), Exclude = new List<Range>();
            public Field F1, F2;        //Stored checksums
        }

        private struct Range
        {
            public long Start, End;     //End is inclusive, like in the configs
            public Range(long s, long e) { Start = s; End = e; }
            public long Length { get { return End - Start + 1; } }
        }

        private struct Field
        {
            public bool Valid;
            public long Addr;
            public int Bytes;
            public string Type;
        }

        private sealed class SeekDef
        {
            public string Name, Pattern;
            public long Offset;
            public int Hit;
            public bool Msb, Signed;
        }

        private sealed class Files
        {
            private readonly SortedDictionary<string, string> index = new SortedDictionary<string, string>(StringComparer.Ordinal);
            public readonly List<Rule> Rules = new List<Rule>();

            public Files(string root)
            {
                List<string> all = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories).ToList();
                all.Sort(StringComparer.Ordinal);
                foreach (string f in all)
                {
                    string key = Path.GetFileName(f).ToLowerInvariant();
                    if (!index.ContainsKey(key))
                        index.Add(key, f);
                }
                foreach (XElement e in XDocument.Load(index["autodetect.xml"]).Root.Elements())
                {
                    Rule r = new Rule();
                    r.Platform = T(e, "xml").ToLowerInvariant();
                    if (r.Platform.EndsWith(".xml", StringComparison.Ordinal))
                        r.Platform = r.Platform.Substring(0, r.Platform.Length - 4);
                    r.Group = I(e, "group");
                    r.Logic = T(e, "grouplogic");
                    r.Address = T(e, "address");
                    r.Compare = T(e, "compare");
                    r.HexData = T(e, "hexdata");
                    ulong.TryParse(T(e, "data"), NumberStyles.Integer, CultureInfo.InvariantCulture, out r.Data);
                    Rules.Add(r);
                }
            }

            public string Find(string name)
            {
                string f;
                return index.TryGetValue(name.ToLowerInvariant(), out f) ? f : null;
            }

            private static string T(XElement e, string name)
            {
                XElement x = e.Element(name);
                return x == null ? "" : x.Value.Trim();
            }

            private static int I(XElement e, string name)
            {
                int v;
                int.TryParse(T(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
                return v;
            }

            private static int Method(XElement e, int nr)
            {
                //Both properties set the same field in the app and the number comes last in the files
                string n = T(e, "CS" + nr + "Method");
                if (n.Length > 0)
                    return int.Parse(n, CultureInfo.InvariantCulture);
                string[] names = { "none", "crc16", "crc32", "bytesum", "wordsum", "dwordsum", "boschinv", "ngc3" };
                int i = Array.IndexOf(names, T(e, "Checksum" + nr + "Method").ToLowerInvariant());
                return i < 0 ? 0 : i;
            }

            public List<Seg> Segments(string platform, out bool msb, out string seekFile)
            {
                msb = true;
                string segFile = platform + ".xml";
                seekFile = "SegmentSeek-" + platform.Split('.')[0] + ".xml";
                string pf = Find(platform + "-platform.xml");
                if (pf != null)
                {
                    XElement root = XDocument.Load(pf).Root;
                    msb = T(root, "MSB") != "false";
                    if (T(root, "SegmentFile").Length > 0)
                        segFile = T(root, "SegmentFile");
                    if (T(root, "SegmentSeekFile").Length > 0)
                        seekFile = T(root, "SegmentSeekFile");
                }
                List<Seg> segs = new List<Seg>();
                foreach (XElement e in XDocument.Load(Find(segFile)).Root.Elements())
                {
                    Seg s = new Seg();
                    s.Index = segs.Count;
                    s.Name = T(e, "Name");
                    s.Addresses = T(e, "Addresses");
                    s.CS1Address = T(e, "CS1Address"); s.CS2Address = T(e, "CS2Address");
                    s.CS1Blocks = T(e, "CS1Blocks"); s.CS2Blocks = T(e, "CS2Blocks");
                    s.Method1 = Method(e, 1); s.Method2 = Method(e, 2);
                    s.Comp1 = I(e, "CS1Complement"); s.Comp2 = I(e, "CS2Complement");
                    s.Swap1 = T(e, "CS1SwapBytes") == "true"; s.Swap2 = T(e, "CS2SwapBytes") == "true";
                    s.Cvn = I(e, "CVN");
                    s.Eeprom = T(e, "Eeprom") == "true";
                    s.PN = T(e, "PNAddr"); s.Ver = T(e, "VerAddr"); s.SegNr = T(e, "SegNrAddr");
                    s.ExtraInfo = T(e, "ExtraInfo");
                    s.CheckWords = T(e, "CheckWords");
                    s.SearchAddresses = T(e, "SearchAddresses"); s.SearchFor = T(e, "Searchfor");
                    segs.Add(s);
                }
                return segs;
            }

            public List<SeekDef> Seeks(string file)
            {
                List<SeekDef> l = new List<SeekDef>();
                string f = Find(file);
                if (f == null)
                    return l;
                foreach (XElement e in XDocument.Load(f).Root.Elements())
                {
                    SeekDef d = new SeekDef();
                    d.Name = T(e, "Name");
                    d.Pattern = T(e, "SearchStr");
                    long.TryParse(T(e, "Offset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out d.Offset);
                    d.Hit = Math.Max(1, I(e, "UseHit"));
                    d.Msb = T(e, "MSB") != "false";
                    d.Signed = T(e, "SignedOffset") == "true";
                    l.Add(d);
                }
                return l;
            }
        }

        /// <summary>One start-end pair of an address line: literal, or read from pointer cells in the image</summary>
        private sealed class Slot
        {
            public long Cell = -1, EndCell = -1;            //Address of pointers
            public long StartLit, EndLit;
            public bool EndFromEof, IsLength;
            public int Width = 4;
            public long Offset, EndOffset;
            public long MulS = 1, PlusS, MulE = 1, PlusE;
            public string SeekStart, SeekEnd;
            public bool Literal { get { return Cell < 0 && EndCell < 0 && SeekStart == null; } }
        }

        //---------------------------------------------------------------- the builder

        private sealed class Builder
        {
            private readonly string platform, variant;
            private readonly Prng rnd;
            private readonly List<Rule> rules, extraRules = new List<Rule>();
            private readonly List<Seg> segs;
            private readonly List<SeekDef> seeks;
            private readonly bool msb;
            private byte[] buf;
            private bool[] written;     //Constants, pointers and header fields: never changed again
            private bool[] sumField;    //Stored checksums
            private bool[] region;      //Belongs to a pointed/searched segment
            private bool[] literal;     //Belongs to a segment with fixed address (others may be nested in it)

            private const string Upper = "ABCDEFGHJKLMNPRSTUVWXYZ";
            private const string AlNum = "0123456789ABCDEFGHJKLMNPRSTUVWXYZ";
            private const string Digits = "0123456789";

            public Builder(Files files, string platform, string variant, int attempt)
            {
                this.platform = platform;
                this.variant = variant;
                //badsum, truncated etc. start from the same image as good
                rnd = new Prng(platform + "/" + attempt.ToString(CultureInfo.InvariantCulture));
                rules = files.Rules.Where(r => r.Platform == platform).ToList();
                if (variant == "multimatch")
                    extraRules = files.Rules.Where(r => r.Platform == "p01-p59").ToList();
                string seekFile;
                segs = files.Segments(platform, out msb, out seekFile);
                seeks = files.Seeks(seekFile);
            }

            public void Run()
            {
                long size = PickSize();
                buf = rnd.Bytes((int)size);
                written = new bool[size];
                sumField = new bool[size];
                region = new bool[size];
                literal = new bool[size];

                WriteRuleConstants(rules);
                WriteRuleConstants(extraRules);
                //All 512 KB images with the A5 5A mark also match the v6-96-97 rules, unless there is no code at 7FF8
                if (platform == "l4-98" || platform == "l4-98-on" || platform == "p08-03-05-l6")
                    Write(0x7FF8, 8, ulong.MaxValue);
                if (variant == "stock")
                    PrepareStock();
                ReserveFixedAreas();
                PlaceHeaderSegments();
                PlaceOtherSegments();
                PlaceSeekSegments();
                foreach (Seg s in segs)
                    PlaceChecksumFields(s);
                foreach (Seg s in segs)
                {
                    s.Sum1 = ChecksumBlocks(s, s.CS1Blocks, 1);
                    s.Sum2 = ChecksumBlocks(s, s.CS2Blocks, 2);
                }
                foreach (Seg s in segs)
                    WriteHeaderFields(s);
                if (variant == "stock")
                    ForceStockCvns();
                StoreChecksums();
            }

            //------------------------------------------------ autodetect rules

            private long PickSize()
            {
                foreach (string h in SizeHints)
                {
                    string[] p = h.Split('=');
                    if (p[0] == platform)
                        return Hex(p[1]);
                }
                List<Rule> sizes = rules.Where(r => r.Address == "filesize").ToList();
                if (sizes.Count == 0)
                    throw new InvalidOperationException("No size for " + platform);
                Rule s = sizes.FirstOrDefault(r => r.Compare == "==") ?? sizes[0];
                if (variant == "1mb" || variant == "512k")
                    s = sizes[1];
                if (s.Compare == "==")
                    return (long)s.Data;
                return ((long)s.Data + 1 + 0xFFFF) & ~0xFFFFL;      //">": next 64 KB boundary
            }

            private void WriteRuleConstants(List<Rule> list)
            {
                foreach (IGrouping<int, Rule> g in list.GroupBy(r => r.Group))
                {
                    List<Rule> data = g.Where(r => r.Address != "filesize" && r.Compare == "==").ToList();
                    if (g.First().Logic == "Or")
                    {
                        if (g.Any(r => r.Address == "filesize"))
                            continue;
                        data = data.Take(1).ToList();
                    }
                    foreach (Rule r in data)
                    {
                        long addr;
                        byte[] value;
                        Constant(r, buf.Length, out addr, out value);
                        for (int i = 0; i < value.Length; i++)
                        {
                            buf[addr + i] = value[i];
                            written[addr + i] = true;
                        }
                    }
                }
            }

            //Address and expected bytes. Autodetect runs before the platform config is loaded, so it is always big endian.
            private static void Constant(Rule r, long size, out long addr, out byte[] value)
            {
                string[] p = r.Address.Split(':');
                addr = Hex(p[0].Replace("@", ""));
                if (p[0].EndsWith("@", StringComparison.Ordinal))
                    addr = size - addr;
                if (r.HexData.Length > 0)
                {
                    value = new byte[r.HexData.Length / 2];
                    for (int i = 0; i < value.Length; i++)
                        value[i] = (byte)Hex(r.HexData.Substring(2 * i, 2));
                    return;
                }
                int n = 2;
                if (p.Length > 1)
                    n = p[1] == "1" ? 1 : p[1] == "2" ? 2 : p[1] == "8" ? 8 : 4;
                value = new byte[n];
                for (int i = 0; i < n; i++)
                    value[i] = (byte)(r.Data >> (8 * (n - 1 - i)));
            }

            /// <summary>Independent check of the platform's own rules, mostly for the "!=" ones</summary>
            public bool RulesMatch()
            {
                foreach (IGrouping<int, Rule> g in rules.GroupBy(r => r.Group))
                {
                    int hits = 0, miss = 0;
                    foreach (Rule r in g)
                        if (RuleMatches(r)) hits++; else miss++;
                    string logic = g.Last().Logic;
                    if ((logic == "And" && miss > 0) || (logic == "Or" && hits == 0) || (logic == "Xor" && hits != 1))
                        return false;
                }
                return true;
            }

            private bool RuleMatches(Rule r)
            {
                ulong v;
                if (r.Address == "filesize")
                    v = (ulong)buf.Length;
                else
                {
                    long addr;
                    byte[] expected;
                    Constant(r, buf.Length, out addr, out expected);
                    if (addr < 0 || addr + expected.Length > buf.Length)
                        return false;
                    if (r.HexData.Length > 0)
                        return !expected.Where((b, i) => buf[addr + i] != b).Any();
                    v = 0;
                    for (int i = 0; i < expected.Length; i++)
                        v = (v << 8) | buf[addr + i];
                }
                switch (r.Compare)
                {
                    case "==": return v == r.Data;
                    case "!=": return v != r.Data;
                    case "<": return v < r.Data;
                    case ">": return v > r.Data;
                    default: return false;
                }
            }

            //------------------------------------------------ image access

            private ulong Read(long addr, int bytes)
            {
                ulong v = 0;
                for (int i = 0; i < bytes; i++)
                    v = (v << 8) | buf[addr + (msb ? i : bytes - 1 - i)];
                return v;
            }

            private void Write(long addr, int bytes, ulong value)
            {
                byte[] b = new byte[bytes];
                for (int i = 0; i < bytes; i++)
                    b[msb ? bytes - 1 - i : i] = (byte)(value >> (8 * i));
                Write(addr, b);
            }

            //Bytes which already have a meaning (detection constants, pointers, checksums) keep it
            private void Write(long addr, byte[] value)
            {
                for (int i = 0; i < value.Length; i++)
                {
                    if (addr + i < 0 || addr + i >= buf.Length || written[addr + i] || sumField[addr + i])
                        continue;
                    buf[addr + i] = value[i];
                    written[addr + i] = true;
                }
            }

            private static void Mark(bool[] map, long start, long end)
            {
                for (long a = Math.Max(0, start); a <= end && a < map.Length; a++)
                    map[a] = true;
            }

            /// <summary>First free area. Prefers areas outside of fixed-address segments.</summary>
            private long Allocate(long length, long min, long max, long align)
            {
                max = Math.Min(max, buf.Length - 1);
                for (int pass = 0; pass < 2; pass++)
                {
                    long start = (min + align - 1) / align * align;
                    while (start + length - 1 <= max)
                    {
                        long a = start + length - 1;
                        while (a >= start && !(region[a] || written[a] || sumField[a] || (pass == 0 && literal[a])))
                            a--;
                        if (a < start)
                        {
                            Mark(region, start, start + length - 1);
                            return start;
                        }
                        start = (a + align) / align * align;
                    }
                }
                throw new InvalidOperationException("No free space in " + platform);
            }

            //------------------------------------------------ address lines

            private static List<Slot> ParseBlocks(string line)
            {
                List<Slot> slots = new List<Slot>();
                if (line.Length == 0 || line == "Search")       //"Search": the address is in SearchAddresses
                    return slots;
                long[] mul = { 1, 0, 1, 0 };
                int br = line.IndexOf('[');
                if (br >= 0)
                {
                    string[] m = line.Substring(br + 1, line.IndexOf(']') - br - 1).Split(new char[] { '*', '+' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < 4 && m.Length == 4; i++)
                        mul[i] = Hex(m[i]);
                    line = line.Substring(0, br);
                }
                foreach (string part in line.Split(','))
                {
                    string[] se = part.Split('-');
                    Slot s = new Slot { MulS = mul[0], PlusS = mul[1], MulE = mul[2], PlusE = mul[3] };
                    if (se[0].StartsWith("seek:", StringComparison.Ordinal))
                    {
                        s.SeekStart = se[0].Substring(5);
                        s.SeekEnd = se[1].Substring(5);
                        slots.Add(s);
                        continue;
                    }
                    int count = 1;
                    string a = TakeOffset(se[0], out s.Offset);
                    if (a.Contains("*"))
                    {
                        count = int.Parse(a.Split('*')[1], CultureInfo.InvariantCulture);
                        a = a.Split('*')[0];
                    }
                    if (a.Contains(":2"))
                    {
                        s.Width = 2;
                        a = a.Split(':')[0];
                    }
                    bool ptr = a.StartsWith("@", StringComparison.Ordinal);
                    s.StartLit = Hex(a.Replace("@", ""));
                    if (ptr)
                        s.Cell = s.StartLit;
                    if (se.Length > 1)
                    {
                        string b = TakeOffset(se[1], out s.EndOffset);
                        if (b.StartsWith("L", StringComparison.Ordinal))
                        {
                            s.IsLength = true;
                            b = b.Substring(1);
                        }
                        s.EndLit = Hex(b.Replace("@", ""));
                        if (b.StartsWith("@", StringComparison.Ordinal))
                            s.EndCell = s.EndLit;
                        else if (b.EndsWith("@", StringComparison.Ordinal))
                            s.EndFromEof = true;
                        slots.Add(s);
                    }
                    else
                    {
                        for (int i = 0; i < count; i++)
                        {
                            Slot c = new Slot { MulS = s.MulS, PlusS = s.PlusS, MulE = s.MulE, PlusE = s.PlusE, Width = s.Width, Offset = s.Offset };
                            c.Cell = s.Cell + 2 * i * s.Width;
                            c.EndCell = c.Cell + s.Width;
                            slots.Add(c);
                        }
                    }
                }
                return slots;
            }

            private static string TakeOffset(string s, out long offset)
            {
                offset = 0;
                int i = s.IndexOfAny(new char[] { '<', '>' });
                if (i < 0)
                    return s;
                offset = Hex(s.Substring(i + 1));
                if (s[i] == '<')
                    offset = -offset;
                return s.Substring(0, i);
            }

            private bool Known(Slot s)
            {
                return (s.Cell < 0 || written[s.Cell]) && (s.EndCell < 0 || written[s.EndCell]);
            }

            private long EvalStart(Slot s)
            {
                long v = s.Cell >= 0 ? (long)Read(s.Cell, s.Width) : s.StartLit;
                return unchecked((uint)((uint)(v + s.Offset) * s.MulS + s.PlusS));
            }

            private long EvalEnd(Slot s)
            {
                long v = s.EndCell >= 0 ? (long)Read(s.EndCell, s.Width) : s.EndFromEof ? buf.Length - s.EndLit - 1 : Math.Min(s.EndLit, buf.Length - 1);
                v = unchecked((uint)(v + (s.EndOffset != 0 ? s.EndOffset : s.Offset)));
                if (s.IsLength)
                    v = EvalStart(s) - 1 + v;
                return unchecked((uint)(v * s.MulE + s.PlusE));
            }

            private Range Assign(Slot s, long start, long end)
            {
                if (s.Cell >= 0 && !written[s.Cell])
                    Write(s.Cell, s.Width, unchecked((uint)((start - s.PlusS) / s.MulS - s.Offset)));
                if (s.EndCell >= 0 && !written[s.EndCell])
                {
                    long v = s.IsLength ? end - start + 1 : (end - s.PlusE) / s.MulE;
                    Write(s.EndCell, s.Width, unchecked((uint)(v - (s.EndOffset != 0 ? s.EndOffset : s.Offset))));
                }
                return new Range(EvalStart(s), EvalEnd(s));
            }

            private static Field ParseField(string line, Seg s)
            {
                Field f = new Field { Bytes = 2, Type = "int" };
                line = line.Split(',')[0];
                if (line.Length == 0 || line.StartsWith("seek:", StringComparison.Ordinal) || line.StartsWith("GM-V6", StringComparison.Ordinal) || line.StartsWith("filename", StringComparison.Ordinal))
                    return f;
                string[] p = line.Split(':');
                if (p.Length > 1)
                    int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out f.Bytes);
                if (p.Length > 2)
                    f.Type = p[2].ToLowerInvariant();
                uint v;
                if (!TryHex(p[0].Replace("#", ""), out v))
                    return f;
                f.Valid = true;
                f.Addr = v;
                if (p[0].StartsWith("#", StringComparison.Ordinal) && s != null && s.Blocks.Count > 0)
                    f.Addr += s.Blocks[0].Start;
                return f;
            }

            private static bool Absolute(string line, out Field f)
            {
                f = ParseField(line, null);
                return f.Valid && !line.StartsWith("#", StringComparison.Ordinal);
            }

            //Highest offset used by "#x" fields of the segment
            private static long HeaderExtent(Seg s)
            {
                long max = 0;
                List<string> l = new List<string> { s.CS1Address, s.CS2Address, s.PN, s.Ver, s.SegNr };
                foreach (string x in s.ExtraInfo.Split(','))
                    if (x.IndexOf(':') > 0)
                        l.Add(x.Substring(x.IndexOf(':') + 1));
                foreach (string f in l)
                    if (f.StartsWith("#", StringComparison.Ordinal))
                    {
                        Field x = ParseField(f, null);
                        if (x.Valid)
                            max = Math.Max(max, x.Addr + Math.Max(x.Bytes, 4));
                    }
                return max;
            }

            //------------------------------------------------ segment placement

            private void ReserveFixedAreas()
            {
                foreach (Seg s in segs)
                {
                    if (s.Eeprom)
                        Mark(region, 0x4000, 0x7FFF);
                    else if (s.SearchAddresses.Length > 0)
                        foreach (Slot x in ParseBlocks(s.SearchAddresses))
                            Mark(region, EvalStart(x), EvalEnd(x));
                    else
                        foreach (Slot x in ParseBlocks(s.Addresses))
                            if (x.Literal)
                                Mark(literal, EvalStart(x), EvalEnd(x));
                }
            }

            private readonly List<KeyValuePair<Seg, long>> headers = new List<KeyValuePair<Seg, long>>();

            /// <summary>
            /// Segments whose pointer table is in their own header, for example "@10024" with checksum at "#1E":
            /// the start address follows from the table. Other pointed segments can be anywhere.
            /// </summary>
            private void PlaceHeaderSegments()
            {
                List<long> cells = new List<long>();        //Ends of pointer pairs
                foreach (Seg s in segs)
                {
                    foreach (string line in new string[] { s.Addresses, s.CS1Blocks, s.CS2Blocks })
                        foreach (Slot x in ParseBlocks(line))
                            cells.Add(Math.Max(x.Cell, x.EndCell) + x.Width);
                    List<Slot> slots = ParseBlocks(s.Addresses);
                    if (s.SearchAddresses.Length > 0 || s.Eeprom || slots.Count == 0 || slots[0].Cell < 0 || written[slots[0].Cell])
                        continue;
                    long b = HeaderBase(s, slots[0].Cell);
                    if (b >= 0)
                        headers.Add(new KeyValuePair<Seg, long>(s, b));
                }
                cells.Sort();
                foreach (KeyValuePair<Seg, long> h in headers)
                {
                    Seg s = h.Key;
                    long start = h.Value;
                    //Must include the header fields and the pointer table after them
                    long need = start + HeaderExtent(s);
                    Field x;
                    foreach (string f in new string[] { s.CS1Address, s.CS2Address, s.PN, s.Ver, s.SegNr })
                        if (Absolute(f, out x))
                            need = Math.Max(need, x.Addr + 8);
                    foreach (long c in cells)
                        if (c > need && c < need + 0x100)
                            need = c;
                    long limit = buf.Length - 1;
                    foreach (KeyValuePair<Seg, long> o in headers)
                        if (o.Value > start)
                            limit = Math.Min(limit, o.Value - 1);
                    long want = Math.Min(limit, Math.Max(need + 0x200, start + buf.Length / 6) | 0xFF);
                    long end = start;
                    while (end < want && !region[end + 1] && !literal[end + 1])
                        end++;
                    if (end < need)
                        throw new InvalidOperationException(platform + ": no space for the header of " + s.Name);
                    Mark(region, start, end);
                    s.Blocks.Add(Assign(ParseBlocks(s.Addresses)[0], start, end));
                }
            }

            private long HeaderBase(Seg s, long cell)
            {
                long b;
                List<long> abs = new List<long>();
                Field x;
                foreach (string f in new string[] { s.CS1Address, s.CS2Address, s.PN, s.SegNr })
                    if (Absolute(f, out x))
                        abs.Add(x.Addr);
                if (abs.Count > 0)
                    b = abs.Min() & ~0xFFFFL;
                else
                {
                    x = ParseField(s.CS1Address, null);
                    long rest = (cell - x.Addr) & 0xFF;
                    if (!x.Valid || cell < x.Addr || rest < 4 || rest > 0x1F)
                        return -1;
                    b = (cell - x.Addr) & ~0xFFL;
                    //Pointers of other segments before this one: it is a row in the table of a common header
                    foreach (Seg o in segs)
                        foreach (Slot y in ParseBlocks(o.Addresses))
                            if (o != s && y.Cell >= b && y.Cell < cell)
                                return -1;
                }
                if (region[b] || literal[b])
                    return -1;
                foreach (KeyValuePair<Seg, long> o in headers)
                    if (b >= o.Value && b < o.Value + 0x1000)
                        return -1;
                return b;
            }

            private void PlaceOtherSegments()
            {
                foreach (Seg s in segs)
                {
                    if (s.Eeprom)
                    {
                        s.Blocks.Add(new Range(0x4000, 0x7FFF));
                        WriteGmEeprom();
                        continue;
                    }
                    if (s.SearchAddresses.Length > 0)
                    {
                        PlaceSearchedSegment(s);
                        continue;
                    }
                    List<Slot> slots = ParseBlocks(s.Addresses);
                    if (slots.Count == 0)
                        s.Blocks.Add(new Range(0, 0));      //Same as the application does for an empty line
                    for (int i = s.Blocks.Count; i < slots.Count; i++)
                        s.Blocks.Add(PlaceSlot(slots[i], i == 0 ? HeaderExtent(s) : 0));
                }
            }

            private Range PlaceSlot(Slot x, long need)
            {
                if (Known(x))
                    return new Range(EvalStart(x), EvalEnd(x));
                long length = 0x200 + 0x10 * rnd.Below((uint)Math.Max(1, Math.Min(0x200, buf.Length / 0x4000)));
                length = Math.Max(length, (need + 0x4F) & ~0xFL);
                if (x.Cell < 0)
                {
                    //Literal start, end is a pointer: up to the end of file, but not to the last word
                    Range r = Assign(x, x.StartLit, buf.Length - 3);
                    Mark(literal, r.Start, r.End);
                    return r;
                }
                if (written[x.Cell])
                {
                    long start = EvalStart(x);
                    Mark(region, start, start + length - 1);
                    return Assign(x, start, start + length - 1);
                }
                long max = x.Width == 2 ? 0xFFFFL * x.MulS : uint.MaxValue;
                long a = Allocate(length, 0, max, 0x10);
                return Assign(x, a, a + length - 1);
            }

            private void PlaceSearchedSegment(Seg s)
            {
                List<Slot> slots = ParseBlocks(s.SearchAddresses);
                string[] what = s.SearchFor.Split(',')[0].Split(':');
                int bytes = what[0].Length / 2;
                ulong value = ulong.Parse(what[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                long offset = Hex(what[1]);
                bool not = what[2].ToLowerInvariant().StartsWith("n", StringComparison.Ordinal);
                int use = (int)rnd.Below((uint)slots.Count);
                if (not)
                    use = 0;
                Range r = new Range(EvalStart(slots[use]), EvalEnd(slots[use]));
                s.Blocks.Add(r);
                if (variant == "noeeprom")
                    return;
                if (!not)
                    Write(r.Start + offset, bytes, value);
                if (s.CheckWords.Length > 0)
                {
                    string[] cw = s.CheckWords.Split(',')[0].Split(':');
                    if (cw.Length == 4)
                        Write(r.Start + Hex(cw[1]), cw[0].Length / 2, Hex(cw[0]));
                }
            }

            //P01/P59 eeprom data, 2001+ layout
            private void WriteGmEeprom()
            {
                long b = rnd.Below(2) == 0 ? 0x4000 : 0x6000;
                uint seed = rnd.Below(0x10000);
                uint key = (seed + 0x5201) & 0xFFFF;
                key = (((key >> 8) | (key << 8)) + 0x9738) & 0xFFFF;
                key = unchecked(0xFFFF - key - 0xD428) & 0xFFFF;
                if (variant == "badsum")
                    key ^= 0x0110;
                Write(b, 2, seed);
                Write(b + 2, 2, key);
                Write(b + 4, 4, 9380000 + rnd.Below(9999));
                Write(b + 8, Ascii(rnd.Text(12, AlNum)));
                Write(b + 0x14, 4, 9380000 + rnd.Below(9999));
                Write(b + 0x18, 4, 9380000 + rnd.Below(9999));
                Write(b + 0x1C, Ascii(rnd.Text(4, Upper)));
                Write(b + 0x21, Ascii(Vin()));
                Write(b + 0x88, 2, 0xA5A0);
            }

            private static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }

            //The letter I is not allowed in a real VIN, so this can not belong to a vehicle
            private string Vin() { return "SYNTHETIC" + rnd.Text(8, Digits); }

            //------------------------------------------------ "seek:" addresses (SegmentSeek-*.xml)

            private readonly SortedDictionary<string, long> seekTarget = new SortedDictionary<string, long>(StringComparer.Ordinal);
            private readonly SortedDictionary<string, long> seekSite = new SortedDictionary<string, long>(StringComparer.Ordinal);

            private SeekDef FindSeek(string name)
            {
                List<SeekDef> l = seeks.Where(d => d.Name == name).ToList();
                return l.FirstOrDefault(d => d.Pattern.Contains("+D")) ?? l.FirstOrDefault();
            }

            private void PlaceSeekSegments()
            {
                foreach (Seg s in segs)
                {
                    foreach (string[] c in new string[][] { new string[] { s.CS1Blocks, s.CS1Address }, new string[] { s.CS2Blocks, s.CS2Address } })
                    {
                        List<Slot> slots = ParseBlocks(c[0]);
                        if (slots.Count != 1 || slots[0].SeekStart == null || !c[1].StartsWith("seek:", StringComparison.Ordinal))
                            continue;
                        long length = 0x200 + 0x10 * rnd.Below(0x80);
                        long a = Allocate(length + 4, 0, uint.MaxValue, 0x10);
                        PlantSeek(slots[0].SeekStart, a);
                        PlantSeek(slots[0].SeekEnd, a + length - 1);
                        PlantSeek(c[1].Split(':')[1], a + length);
                    }
                    foreach (string line in new string[] { s.PN, s.Ver, s.SegNr, s.ExtraInfo })
                        foreach (string part in line.Split(','))
                            if (part.StartsWith("seek:", StringComparison.Ordinal))
                                PlantText(part.Split(':'));
                }
            }

            private static string[] SeekBytes(SeekDef d)
            {
                string[] p = d.Pattern.Split('+')[0].Trim().Split(' ');
                return p.Select(x => x == "@" || x == "#" ? "*" : x.Replace("#", "")).ToArray();
            }

            //The signature, written once for all definitions which share it (cs1, start1, end1...)
            private long Site(SeekDef d)
            {
                string[] bytes = SeekBytes(d);
                string pattern = string.Join(" ", bytes);
                for (int hit = 1; hit <= d.Hit; hit++)      //Hit 2 must be after hit 1
                {
                    if (seekSite.ContainsKey(pattern + "/" + hit))
                        continue;
                    long a = Allocate(0x100, 0x100, uint.MaxValue, 0x10) + 0x20;
                    for (int i = 0; i < bytes.Length; i++)
                        if (bytes[i] != "*")
                            Write(a + i, new byte[] { (byte)Hex(bytes[i]) });
                    seekSite.Add(pattern + "/" + hit, a);
                }
                return seekSite[pattern + "/" + d.Hit];
            }

            //Positions of the address operand in the signature
            private static List<int> Operand(SeekDef d)
            {
                string[] p = d.Pattern.Trim().Split(' ');
                string mark = d.Pattern.Contains("@") ? "@" : "*";
                List<int> pos = Enumerable.Range(0, p.Length).Where(i => p[i] == mark).Take(4).ToList();
                if (!d.Msb)
                    pos.Reverse();
                return pos;
            }

            private void PlantSeek(string name, long target)
            {
                SeekDef d = FindSeek(name);
                if (d == null)
                    return;
                long site = Site(d);
                long value = target - d.Offset;
                int jump = d.Pattern.IndexOf("+D", StringComparison.Ordinal);
                if (jump >= 0)
                    Write(site + int.Parse(d.Pattern.Substring(jump + 2), CultureInfo.InvariantCulture), 4, unchecked((uint)value));
                else
                {
                    List<int> pos = Operand(d);
                    if (d.Signed && (value & 0xFFFF) > 0x8000)
                        value += 0x10000;                   //High word of lis/addi pair
                    for (int i = 0; i < pos.Count; i++)
                        Write(site + pos[i], new byte[] { (byte)(value >> (8 * (pos.Count - 1 - i))) });
                }
                seekTarget[name] = target;
            }

            //PN, version or info text found with seek: "seek:name:bytes:type"
            private void PlantText(string[] p)
            {
                SeekDef d = FindSeek(p[1]);
                if (d == null || seekTarget.ContainsKey(p[1]))
                    return;
                int bytes = int.Parse(p[2], CultureInfo.InvariantCulture);
                long target;
                if (d.Pattern.StartsWith("#", StringComparison.Ordinal))
                    target = Site(d) + d.Offset;            //Relative to the signature
                else
                {
                    //Other definitions may already have written the same operand with a different offset
                    List<int> pos = Operand(d);
                    long site = Site(d);
                    if (written[site + pos[0]])
                        target = pos.Aggregate(0L, (v, i) => (v << 8) | buf[site + i]) + d.Offset;
                    else
                    {
                        target = pos.Count == 2 ? Allocate(0x80, d.Offset + 0x100, d.Offset + 0xFFFF, 0x10) : Allocate((bytes + 15) & ~15, 0, uint.MaxValue, 0x10);
                        PlantSeek(p[1], target);
                    }
                }
                seekTarget[p[1]] = target;
                if (p.Length > 3 && p[3].ToLowerInvariant() == "text")
                    Write(target, Ascii(rnd.Text(bytes, bytes > 25 ? "0123456789ABCDEF/ ." : Digits)));
            }

            //------------------------------------------------ header fields

            private void WriteHeaderFields(Seg s)
            {
                if (s.Eeprom || (variant == "noeeprom" && s.SearchAddresses.Length > 0))
                    return;
                bool boot = s.Name.ToLowerInvariant().Contains("boot");
                Field nr = ParseField(s.SegNr, s);
                if (nr.Valid)
                    WriteValue(nr, (uint)(s.Name == "OS" ? 1 : boot ? 99 : s.Index + 1), (s.Index + 1).ToString("D" + nr.Bytes, CultureInfo.InvariantCulture));
                Stock st = null;
                if (stock != null)
                    stock.TryGetValue(s.Name, out st);
                Field pn = ParseField(s.PN, s);
                if (pn.Valid)
                {
                    if (pn.Bytes == 3 && pn.Type == "int")
                        pn.Bytes = 4;       //The application reads 4 bytes when 3 is defined
                    uint v = 12500000 + rnd.Below(150000);
                    WriteValue(pn, st != null ? st.PN : v, pn.Bytes == 17 ? Vin() : rnd.Text(pn.Bytes, Digits));
                }
                Field ver = ParseField(s.Ver, s);
                if (ver.Valid)
                {
                    string t = rnd.Text(ver.Bytes, Upper);
                    WriteValue(ver, rnd.Below(100), st != null ? st.Ver : t);
                }
                foreach (string part in s.ExtraInfo.Split(','))
                {
                    string[] p = part.Trim().Split(':');
                    if (p.Length < 3 || p[0] == "seek")
                        continue;
                    string a = p[1];
                    long cw = 0;
                    if (a.Contains("CW"))
                    {
                        string[] c = s.CheckWords.Split(',')[0].Split(':');
                        if (c.Length != 4 || !a.StartsWith(c[3] + "+", StringComparison.Ordinal))
                            continue;
                        a = a.Substring(c[3].Length + 1);
                        cw = s.Blocks[0].Start + Hex(c[2]);
                    }
                    Field x = ParseField(string.Join(":", new string[] { a }.Concat(p.Skip(2)).ToArray()), s);
                    if (!x.Valid)
                        continue;
                    x.Addr += cw;
                    string t = p[0].ToLowerInvariant().Contains("vin") && x.Bytes == 17 ? Vin() : rnd.Text(x.Bytes, AlNum);
                    if (x.Type == "text" || x.Bytes == 4)
                        WriteValue(x, 12500000 + rnd.Below(150000), t);
                }
            }

            private void WriteValue(Field f, uint number, string text)
            {
                if (f.Type == "text")
                    Write(f.Addr, Ascii(text));
                else if (f.Bytes == 1 || f.Bytes == 2 || f.Bytes == 4)
                    Write(f.Addr, f.Bytes, number);
            }

            //------------------------------------------------ known part numbers (rows of DB\cvn.mdb)

            private sealed class Stock
            {
                public uint PN;
                public string Ver;
                public int Cvn;         //-1: leave as it is
            }
            private SortedDictionary<string, Stock> stock;

            private void PrepareStock()
            {
                stock = new SortedDictionary<string, Stock>(StringComparer.Ordinal);
                if (platform == "p01-p59")
                {
                    stock.Add("EngineCal", new Stock { PN = 9351549, Ver = "BE", Cvn = 0x506E });     //cvn table, match
                    stock.Add("EngineDiag", new Stock { PN = 15064134, Ver = "FM", Cvn = -1 });       //cvn table, mismatch
                    stock.Add("TransCal", new Stock { PN = 12606270, Ver = "AA", Cvn = 0x0A0D });     //referencecvn only, match
                    stock.Add("TransDiag", new Stock { PN = 12606286, Ver = "AA", Cvn = -1 });        //referencecvn only, mismatch
                    stock.Add("Fuel", new Stock { PN = 10393812, Ver = "\u0001A", Cvn = -1 });        //Unreadable version
                    stock.Add("System", new Stock { PN = 10393813, Ver = "AA", Cvn = 0x5891 });       //referencecvn, byte swapped
                }
                else
                {
                    stock.Add("Engine", new Stock { PN = 12606270, Ver = "AA", Cvn = 0x0A0D });
                    stock.Add("EngineDiag", new Stock { PN = 12606286, Ver = "AA", Cvn = -1 });
                    stock.Add("Fuel", new Stock { PN = 9351549, Ver = "BE", Cvn = 0x506E });          //cvn table, wrong segment number
                }
            }

            //Changes the last 3 words of a segment so that its CRC16 is the wanted one and the word sum stays
            private void ForceStockCvns()
            {
                foreach (Seg s in segs)
                {
                    Stock st;
                    if (!stock.TryGetValue(s.Name, out st) || st.Cvn < 0)
                        continue;
                    StoreChecksum(s, 1);
                    List<Range> blocks = s.Cvn == 1 ? s.Sum1 : s.Sum2;
                    bool swap = s.Cvn == 1 ? s.Swap1 : s.Swap2;
                    int want = swap ? ((st.Cvn >> 8) | (st.Cvn << 8)) & 0xFFFF : st.Cvn;
                    bool inside;
                    byte[] data = Collect(blocks, s.Cvn == 1 ? s.F1 : s.F2, s.Exclude, out inside);
                    int n = data.Length - 6;
                    ushort prefix = Crc16(data, 0, n, 0);
                    int sum = (data[n] << 8 | data[n + 1]) + (data[n + 2] << 8 | data[n + 3]) + (data[n + 4] << 8 | data[n + 5]);
                    byte[] t = new byte[6];
                    bool found = false;
                    for (int i = 0; i < 0x400000 && !found; i++)
                    {
                        int w0 = i & 0xFFFF, w1 = i >> 16, w2 = (sum - w0 - w1) & 0xFFFF;
                        t[0] = (byte)(w0 >> 8); t[1] = (byte)w0;
                        t[2] = (byte)(w1 >> 8); t[3] = (byte)w1;
                        t[4] = (byte)(w2 >> 8); t[5] = (byte)w2;
                        found = Crc16(t, 0, 6, prefix) == want;
                    }
                    if (!found)
                        throw new InvalidOperationException("CVN not found for " + s.Name);
                    Write(blocks[blocks.Count - 1].End - 5, t);
                }
            }

            //------------------------------------------------ checksums

            private void PlaceChecksumFields(Seg s)
            {
                if (s.Eeprom)
                    return;
                if (s.CS1Address.StartsWith("GM-V6", StringComparison.Ordinal))
                {
                    PlaceV6(s);
                    return;
                }
                s.F1 = ChecksumField(s.CS1Address, s, s.Method1);
                s.F2 = ChecksumField(s.CS2Address, s, s.Method2);
            }

            private Field ChecksumField(string line, Seg s, int method)
            {
                Field f = ParseField(line, s);
                if (line.StartsWith("seek:", StringComparison.Ordinal))
                {
                    string[] p = line.Split(':');
                    f.Valid = seekTarget.TryGetValue(p[1], out f.Addr);
                    f.Bytes = p.Length > 2 ? int.Parse(p[2], CultureInfo.InvariantCulture) : 2;
                }
                if (method == 0)
                    f.Valid = false;
                if (f.Valid)
                    Mark(sumField, f.Addr, f.Addr + f.Bytes - 1);
                return f;
            }

            /// <summary>
            /// GM V6: OS number is before the A5 5A mark at the end of file. The checksum address is an operand near the
            /// code which reads the OS number, or in GM-V6.txt.
            /// </summary>
            private void PlaceV6(Seg s)
            {
                long mark = buf.Length - 2;
                if (!written[mark])
                    mark = buf.Length - 4;
                long pn = mark - 4;
                uint os = 9390000 + rnd.Below(9999);
                Write(pn, 4, variant == "txt" ? 9352613u : os);
                s.Exclude.Add(new Range(pn, pn + 3));
                s.F1 = new Field { Valid = true, Bytes = 4, Type = "hex", Addr = 0x7231A };
                if (variant == "unknownos")
                {
                    s.F1.Valid = false;     //The application adds the OS to GM-V6.txt and has no checksum address
                    return;
                }
                if (variant != "txt")
                {
                    s.F1.Addr = Allocate(0x10, 0x10000, uint.MaxValue, 0x10) + 6;
                    long code = Allocate(0x40, 0x9000, uint.MaxValue, 0x10);
                    byte op = (byte)(buf.Length == 0x40000 ? 0x20 : 0x26);
                    Write(code, new byte[] { op, 0x39 });               //move.l (OS address), dn
                    Write(code + 2, 4, (uint)(buf.Length - 6));
                    Write(code + 22, new byte[] { op, 0x39 });          //move.l (checksum address), dn
                    Write(code + 24, 4, (uint)s.F1.Addr);
                    for (int i = 0; i < 0x40; i += 2)
                        Write(code + i, 2, 0x4E71);                     //nop to the rest
                }
                Mark(sumField, s.F1.Addr, s.F1.Addr + 3);
            }

            private List<Range> ChecksumBlocks(Seg s, string line, int nr)
            {
                List<Range> result = new List<Range>();
                List<Slot> slots = ParseBlocks(line);
                if (slots.Count == 0)
                {
                    result.Add(new Range(0, 0));
                    return result;
                }
                List<Slot> open = slots.Where(x => x.SeekStart == null && !Known(x)).ToList();
                Queue<Range> pieces = new Queue<Range>(open.Count > 0 ? SplitCoverage(s, nr, open.Count) : new List<Range>());
                foreach (Slot x in slots)
                {
                    long a, b;
                    if (x.SeekStart != null)
                    {
                        if (seekTarget.TryGetValue(x.SeekStart, out a) && seekTarget.TryGetValue(x.SeekEnd, out b))
                            result.Add(new Range(a, b));
                    }
                    else if (open.Contains(x))
                    {
                        Range p = pieces.Dequeue();
                        result.Add(Assign(x, p.Start, p.End));
                    }
                    else
                        result.Add(new Range(EvalStart(x), EvalEnd(x)));
                }
                return result;
            }

            //Parts of the segment, without the stored checksums which can not be included, in exactly "count" pieces
            private List<Range> SplitCoverage(Seg s, int nr, int count)
            {
                List<Range> parts = new List<Range>(s.Blocks);
                foreach (Seg o in segs)
                {
                    if (o.F1.Valid && o != s)
                        Cut(parts, o.F1);
                    if (o.F2.Valid && !(o == s && nr == 2))
                        Cut(parts, o.F2);
                }
                List<Range> without = new List<Range>(parts);
                Field own = nr == 1 ? s.F1 : s.F2;
                if (own.Valid)
                    Cut(without, own);
                if (without.Count <= count)
                    parts = without;
                if (parts.Count > count)
                    parts = parts.OrderByDescending(p => p.Length).ThenBy(p => p.Start).Take(count).OrderBy(p => p.Start).ToList();
                while (parts.Count < count)
                {
                    int big = 0;
                    for (int i = 1; i < parts.Count; i++)
                        if (parts[i].Length > parts[big].Length)
                            big = i;
                    Range r = parts[big];
                    long mid = r.Start + (r.Length / 2 & ~3L);
                    while (own.Valid && mid > own.Addr && mid < own.Addr + own.Bytes)
                        mid += 4;
                    parts[big] = new Range(r.Start, mid - 1);
                    parts.Insert(big + 1, new Range(mid, r.End));
                }
                return parts;
            }

            private static void Cut(List<Range> parts, Field f)
            {
                long a = f.Addr, b = f.Addr + f.Bytes - 1;
                List<Range> result = new List<Range>();
                foreach (Range r in parts)
                {
                    if (b < r.Start || a > r.End)
                    {
                        result.Add(r);
                        continue;
                    }
                    if (a > r.Start)
                        result.Add(new Range(r.Start, a - 1));
                    if (b < r.End)
                        result.Add(new Range(b + 1, r.End));
                }
                parts.Clear();
                parts.AddRange(result);
            }

            private void StoreChecksums()
            {
                //Segments can be nested or include each other's checksum: repeat until nothing changes
                for (int round = 0; round < 6; round++)
                {
                    bool changed = false;
                    foreach (Seg s in segs)
                    {
                        changed |= StoreChecksum(s, 1);
                        changed |= StoreChecksum(s, 2);
                    }
                    if (!changed)
                        return;
                }
            }

            private bool StoreChecksum(Seg s, int nr)
            {
                Field f = nr == 1 ? s.F1 : s.F2;
                ulong v;
                if (!f.Valid || f.Addr + f.Bytes > buf.Length || !Calculate(s, nr, out v))
                    return false;
                bool changed = false;
                for (int i = 0; i < f.Bytes; i++)
                {
                    byte b = (byte)(v >> (8 * (msb ? f.Bytes - 1 - i : i)));
                    if (written[f.Addr + i] || buf[f.Addr + i] == b)
                        continue;
                    buf[f.Addr + i] = b;
                    changed = true;
                }
                return changed;
            }

            private bool Calculate(Seg s, int nr, out ulong sum)
            {
                sum = 0;
                Field f = nr == 1 ? s.F1 : s.F2;
                bool inside;
                byte[] d = Collect(nr == 1 ? s.Sum1 : s.Sum2, f, s.Exclude, out inside);
                if (d == null)
                    return false;
                switch (nr == 1 ? s.Method1 : s.Method2)
                {
                    case 1: sum = Crc16(d, 0, d.Length, 0); break;
                    case 2: sum = Crc32(d); break;
                    case 3:
                        foreach (byte b in d)
                            sum += b;
                        break;
                    case 4: sum = WordSum(d); break;
                    case 6:
                        //Sum and its inverse in 8 bytes. If those are in the range they add 2 * 0xFFFF
                        sum = WordSum(d) + (inside ? 0x1FFFEUL : 0);
                        sum = msb ? (sum << 32) + (0xFFFFFFFF - sum) : ((0xFFFFFFFF - sum) << 32) + sum;
                        break;
                    case 7: sum = CrcMsb8005(d); break;
                    default: throw new NotSupportedException("Checksum method of " + s.Name);
                }
                int comp = nr == 1 ? s.Comp1 : s.Comp2;
                if (comp == 1)
                    sum = ~sum;
                if (comp == 2)
                    sum = unchecked(~sum + 1);
                if (f.Bytes < 8)
                    sum &= (1UL << (8 * f.Bytes)) - 1;
                if (nr == 1 ? s.Swap1 : s.Swap2)
                {
                    ulong r = 0;
                    for (int i = 0; i < f.Bytes; i++)
                        r = (r << 8) | ((sum >> (8 * i)) & 0xFF);
                    sum = r;
                }
                return true;
            }

            //Bytes of the blocks without the stored checksum and excluded ranges. null = the ranges make no sense
            private byte[] Collect(List<Range> blocks, Field f, List<Range> exclude, out bool inside)
            {
                inside = false;
                foreach (Range r in blocks)
                {
                    if (r.Start > r.End || r.End >= buf.Length)
                        return null;
                    if (f.Valid && f.Addr >= r.Start && f.Addr <= r.End)
                    {
                        inside = true;
                        if (f.Addr + f.Bytes - 1 > r.End)
                            return null;
                    }
                }
                List<Range> l = new List<Range>(blocks);
                if (f.Valid)
                    Cut(l, f);
                foreach (Range x in exclude)
                    Cut(l, new Field { Addr = x.Start, Bytes = (int)x.Length });
                byte[] d = new byte[l.Sum(r => r.Length)];
                long pos = 0;
                foreach (Range r in l)
                {
                    Array.Copy(buf, r.Start, d, pos, r.Length);
                    pos += r.Length;
                }
                return d;
            }

            private ulong WordSum(byte[] d)
            {
                ulong sum = 0;
                for (int i = 0; i + 1 < d.Length; i += 2)
                    sum += (ulong)(msb ? d[i] << 8 | d[i + 1] : d[i + 1] << 8 | d[i]);
                return sum;
            }

            //CRC-16/ARC
            private static ushort Crc16(byte[] d, int start, int count, ushort crc)
            {
                for (int i = start; i < start + count; i++)
                {
                    crc ^= d[i];
                    for (int b = 0; b < 8; b++)
                        crc = (ushort)((crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1);
                }
                return crc;
            }

            //CRC-32 (zip)
            private static readonly uint[] crcTable = Enumerable.Range(0, 256).Select(n =>
            {
                uint c = (uint)n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                return c;
            }).ToArray();

            private static uint Crc32(byte[] d)
            {
                uint c = 0xFFFFFFFF;
                foreach (byte b in d)
                    c = crcTable[(c ^ b) & 0xFF] ^ (c >> 8);
                return ~c;
            }

            //"Ngc3" of the application: a table version of CRC-16, polynomial 0x8005, MSB first
            private static ushort CrcMsb8005(byte[] d)
            {
                ushort crc = 0;
                foreach (byte b in d)
                {
                    crc ^= (ushort)(b << 8);
                    for (int i = 0; i < 8; i++)
                        crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x8005 : crc << 1);
                }
                return crc;
            }

            //------------------------------------------------ variants made from the finished image

            public byte[] Finish()
            {
                if (variant == "badsum")
                    Corrupt();
                if (variant == "truncated")
                    return Truncate();
                if (variant == "noseek")
                    buf[Site(FindSeek(ParseBlocks(segs.First(s => s.CS1Blocks.StartsWith("seek:", StringComparison.Ordinal)).CS1Blocks)[0].SeekStart))] ^= 0xFF;
                if (variant == "oddsize")
                {
                    byte[] odd = new byte[buf.Length + 0x123];
                    Array.Copy(buf, odd, buf.Length);
                    return odd;
                }
                return buf;
            }

            //One changed data byte in one segment, a wrong stored checksum in another
            private void Corrupt()
            {
                List<Seg> withSum = segs.Where(s => s.F1.Valid || s.F2.Valid).ToList();
                if (withSum.Count > 0)
                {
                    Seg last = withSum[withSum.Count - 1];
                    Field f = last.F1.Valid ? last.F1 : last.F2;
                    if (!written[f.Addr + f.Bytes - 1])
                        buf[f.Addr + f.Bytes - 1] ^= 0x34;
                }
                Seg data = withSum.Count > 0 ? withSum[Math.Min(1, withSum.Count - 1)] : segs[0];
                Range r = (data.F1.Valid ? data.Sum1 : data.F2.Valid ? data.Sum2 : data.Blocks)[0];
                for (long a = r.Start + r.Length * 3 / 4; a <= r.End && a < buf.Length; a++)
                    if (!written[a] && !sumField[a])
                    {
                        buf[a] ^= 0x5A;
                        return;
                    }
            }

            //Cut the end off. If the rules allow it (no size, constants near the end) the platform is still detected.
            private byte[] Truncate()
            {
                long size = buf.Length * 5L / 8;
                if (platform == "e83a" || platform == "e83b")
                    size = 0x10400;     //Just after the pointer tables: most segments are outside of the file
                byte[] cut = new byte[size];
                Array.Copy(buf, cut, size);
                foreach (Rule r in rules.Where(x => x.Compare == "==" && x.Address.Contains("@")))
                {
                    long addr;
                    byte[] value;
                    Constant(r, size, out addr, out value);
                    Array.Copy(value, 0, cut, addr, value.Length);
                }
                return cut;
            }
        }
    }
}
