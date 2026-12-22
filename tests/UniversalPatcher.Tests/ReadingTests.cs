using System.Data;
using System.Text;
using UniversalPatcher.Testing;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>Reading and comparing values: parts of the engine that the recorded images reach rarely or not at all.</summary>
[Collection(EngineCollection.Name)]
public sealed class ReadingTests(EngineFixture engine)
{
    private static readonly byte[] Bytes = [0x00, 0xC1, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0x00];

    [Fact]
    public void Numbers_are_read_most_significant_byte_first()
    {
        var pcm = new PcmFile { buf = Bytes };
        Assert.True(pcm.platformConfig.MSB);
        Assert.Equal(0xC1, pcm.ReadByte(1));
        Assert.Equal(0xC123, pcm.ReadUInt16(1));
        Assert.Equal(unchecked((short)0xC123), pcm.ReadInt16(1));
        Assert.Equal(0xC1234567, pcm.ReadUInt32(1));
        Assert.Equal(unchecked((int)0xC1234567), pcm.ReadInt32(1));
        Assert.Equal(0xC123456789ABCDEF, pcm.ReadUInt64(1));
        Assert.Equal(unchecked((long)0xC123456789ABCDEF), pcm.ReadInt64(1));
        Assert.Equal(BitConverter.UInt32BitsToSingle(0xC1234567), pcm.ReadFloat32(1));
        Assert.Equal(BitConverter.UInt64BitsToDouble(0xC123456789ABCDEF), pcm.ReadFloat64(1));
        Assert.Equal(new ulong[] { 0xC1, 0xC123, 0xC1234567, 0xC123456789ABCDEF }, ReadValues(pcm));
    }

    [Fact]
    public void Numbers_are_read_least_significant_byte_first_when_the_platform_says_so()
    {
        var pcm = new PcmFile { buf = Bytes };
        pcm.platformConfig.MSB = false;
        Assert.Equal(0xC1, pcm.ReadByte(1));
        Assert.Equal(0x23C1, pcm.ReadUInt16(1));
        Assert.Equal(0x23C1, pcm.ReadInt16(1));
        Assert.Equal(unchecked((short)0xCDAB), pcm.ReadInt16(6));
        Assert.Equal(0x674523C1u, pcm.ReadUInt32(1));
        Assert.Equal(0x674523C1, pcm.ReadInt32(1));
        Assert.Equal(unchecked((int)0xEFCDAB89), pcm.ReadInt32(5));
        Assert.Equal(0xEFCDAB89674523C1, pcm.ReadUInt64(1));
        Assert.Equal(unchecked((long)0xEFCDAB89674523C1), pcm.ReadInt64(1));
        Assert.Equal(BitConverter.UInt32BitsToSingle(0x674523C1), pcm.ReadFloat32(1));
        Assert.Equal(BitConverter.UInt64BitsToDouble(0xEFCDAB89674523C1), pcm.ReadFloat64(1));
        Assert.Equal(new ulong[] { 0xC1, 0x23C1, 0x674523C1, 0xEFCDAB89674523C1 }, ReadValues(pcm));
    }

    [Theory]
    [InlineData("me7_5-good", false)]
    [InlineData("e38-good", true)]
    public void Byte_order_comes_from_the_platform_file(string name, bool msb)
    {
        using var bin = engine.OpenSynthetic(name);
        Assert.Equal(msb, bin.Pcm.platformConfig.MSB);
        byte[] b = bin.Pcm.buf;
        uint expected = msb ? (uint)(b[0x100] << 24 | b[0x101] << 16 | b[0x102] << 8 | b[0x103]) : (uint)(b[0x103] << 24 | b[0x102] << 16 | b[0x101] << 8 | b[0x100]);
        Assert.Equal(expected, bin.Pcm.ReadUInt32(0x100));
    }

    private static IEnumerable<ulong> ReadValues(PcmFile pcm) =>
        new ushort[] { 1, 2, 4, 8 }.Select(n => pcm.ReadValue(new Upatcher.AddressData { Address = 1, Bytes = n }));

    [Theory]
    [InlineData("ABCD", 0xABCDu, "[stock]")]
    [InlineData("0000ABCD", 0xABCDu, "[stock]")]
    [InlineData("ABCD", 0xABCEu, "[modded/R]")]
    // The original swaps four bytes of the two-byte value, so the reversed value itself never matches.
    [InlineData("ABCD", 0xCDABu, "[modded/R]")]
    [InlineData("ABCD", 0xCDAB0000u, "[stock]")]
    public void Reference_list_decides_when_the_stock_list_has_no_answer(string reference, uint calculated, string expected)
    {
        const string PartNumber = "99999992";
        var list = Upatcher.cvnDB.refCvn;
        var (bad, all) = (Upatcher.BadCvnList, Upatcher.ListCVN);
        Upatcher.BadCvnList = [];
        Upatcher.ListCVN = [];
        DataRow row = list.NewRow();
        row["pn"] = PartNumber;
        row["cvn"] = reference;
        list.Rows.Add(row);
        try
        {
            Assert.Equal("[n/a]", Upatcher.CheckStockCVN("99999993", "AA", "1", calculated, false, "x.xml"));
            Assert.Equal(expected, Upatcher.CheckStockCVN(PartNumber, "AA", "1", calculated, false, "x.xml"));
            if (expected == "[stock]")
                Assert.Empty(Upatcher.BadCvnList);
            else
                Assert.Equal((PartNumber, calculated.ToString("X"), "ABCD"), Upatcher.BadCvnList.Select(c => (c.PN, c.cvn, c.ReferenceCvn)).Single());
        }
        finally
        {
            list.Rows.Remove(row);
            Upatcher.BadCvnList = bad;
            Upatcher.ListCVN = all;
        }
    }

    [Theory]
    [InlineData("==", 0x0FFF, false)]
    [InlineData("==", 0x1000, true)]
    [InlineData("==", 0x1001, false)]
    [InlineData("!=", 0x0FFF, true)]
    [InlineData("!=", 0x1000, false)]
    [InlineData("<", 0x0FFF, true)]
    [InlineData("<", 0x1000, false)]
    [InlineData("<", 0x1001, false)]
    [InlineData(">", 0x0FFF, false)]
    [InlineData(">", 0x1000, false)]
    [InlineData(">", 0x1001, true)]
    public void Autodetect_compares_size_and_content_with_the_rule(string compare, int actual, bool match)
    {
        Assert.Equal(match ? "x.xml" : "", Detect(new byte[actual], Rule("x.xml", 1, "And", "filesize", compare, 0x1000)));

        byte[] content = new byte[0x20];
        content[0x12] = (byte)(actual >> 8);
        content[0x13] = (byte)actual;
        Assert.Equal(match ? "x.xml" : "", Detect(content, Rule("x.xml", 1, "And", "12:2", compare, 0x1000)));
        Assert.Equal(match ? "x.xml" : "", Detect(content, Rule("x.xml", 1, "And", "10:4", compare, 0x1000)));
    }

    [Theory]
    [InlineData("And", 0, false)]
    [InlineData("And", 1, false)]
    [InlineData("And", 2, false)]
    [InlineData("And", 3, true)]
    [InlineData("Or", 0, false)]
    [InlineData("Or", 1, true)]
    [InlineData("Or", 3, true)]
    [InlineData("Xor", 0, false)]
    [InlineData("Xor", 1, true)]
    [InlineData("Xor", 2, false)]
    [InlineData("Xor", 3, false)]
    public void Autodetect_combines_the_rules_of_a_group(string logic, int hits, bool match)
    {
        byte[] content = [1, 1, 1, 9];
        for (int i = 0; i < hits; i++)
            content[i] = 5;
        var group = Enumerable.Range(0, 3).Select(i => Rule("x.xml", 1, logic, i + ":1", "==", 5)).ToArray();
        Assert.Equal(match ? "x.xml" : "", Detect(content, group));
        // Every group has to match, and other platforms are judged on their own.
        Assert.Equal("", Detect(content, [.. group, Rule("x.xml", 2, "And", "3:1", "==", 8)]));
        Assert.Equal(match ? "x.xml\ny.xml" : "y.xml", Detect(content, [.. group, Rule("y.xml", 1, "And", "3:1", "==", 9)]));
    }

    [Fact]
    public void Autodetect_reads_from_the_end_through_pointers_and_as_hex()
    {
        byte[] content = [0, 0, 0, 6, 0xAA, 0xBB, 0x12, 0x34, 0x56, 0x78];
        Assert.Equal("x.xml", Detect(content, Rule("x.xml", 1, "And", "2@:2", "==", 0x5678)));
        Assert.Equal("x.xml", Detect(content, Rule("x.xml", 1, "And", "@0:2", "==", 0x1234)));
        Assert.Equal("x.xml", Detect(content, Rule("x.xml", 1, "And", "4:4", "==", 0, "aabb1234")));
        Assert.Equal("", Detect(content, Rule("x.xml", 1, "And", "4:4", "==", 0, "aabb1235")));
        // The last byte is inside of the file, the one after it is not.
        Assert.Equal("x.xml", Detect(content, Rule("x.xml", 1, "And", "9:1", "==", 0x78)));
        Assert.Equal("", Detect(content, Rule("x.xml", 1, "And", "A:1", "!=", 0x78)));
    }

    private static Upatcher.DetectRule Rule(string xml, ushort group, string logic, string address, string compare, ulong data, string hex = "") =>
        new() { xml = xml, group = group, grouplogic = logic, address = address, compare = compare, data = data, hexdata = hex };

    private static string Detect(byte[] content, params Upatcher.DetectRule[] rules)
    {
        var shipped = Upatcher.DetectRules;
        Upatcher.DetectRules = [.. rules];
        try { return Upatcher.AutoDetect(new PcmFile { buf = content, fsize = (uint)content.Length }).ReplaceLineEndings("\n"); }
        finally { Upatcher.DetectRules = shipped; }
    }

    [Fact]
    public void Eeprom_key_is_calculated_from_the_seed_and_written_high_byte_first()
    {
        // No shipped platform makes the original fix this key: its eeprom segment has no checksum blocks.
        using var bin = engine.OpenSynthetic("p01-p59-good");
        PcmFile pcm = bin.Pcm;
        int segment = pcm.Segments.FindIndex(s => s.Eeprom);
        pcm.Segments[segment].CS1Blocks = "0-1";
        byte[] good = [.. pcm.buf];
        int start = pcm.buf[0x4088] == 0xA5 && pcm.buf[0x4089] == 0xA0 ? 0x4000 : 0x6000;
        Assert.Equal((0xA5, 0xA0), (pcm.buf[start + 0x88], pcm.buf[start + 0x89]));
        string seed = Convert.ToHexString(good, start, 2), key = Convert.ToHexString(good, start + 2, 2);
        Assert.NotEqual(key[..2], key[2..]);
        Assert.Equal($" Seed: {seed}, Bin Key {key} [OK]", pcm.segmentinfos[segment].CS1);
        Assert.False(pcm.FixCheckSums());
        Assert.Equal(good, pcm.buf);

        pcm.buf[start + 2] ^= 0x12;
        pcm.buf[start + 3] ^= 0x34;
        string wrong = Convert.ToHexString(pcm.buf, start + 2, 2);
        Assert.Equal($" Seed: {seed}, Bin Key {wrong} * Calculated: {key} [Fail]", pcm.segmentinfos[segment].CS1);
        bin.Recording = true;
        Assert.True(pcm.FixCheckSums());
        Assert.Contains(key + " [Fixed]", bin.Log);
        Assert.Equal(good, pcm.buf);
    }

    [Fact]
    public void The_reason_why_a_file_cannot_be_opened_is_in_the_log()
    {
        using (var missing = new OpenedBin(Path.Combine(engine.DataFolder, "missing.bin")))
        {
            Assert.Null(missing.Pcm.buf);
            Assert.Contains("missing.bin", missing.Log);
        }
        string file = Path.Combine(engine.DataFolder, "locked.bin");
        File.WriteAllBytes(file, new byte[16]);
        using (var other = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Helpers.uPLogger.UpLogUpdated += Record;
            try { Assert.Null(new PcmFile(file, true, "").buf); }
            finally { Helpers.uPLogger.UpLogUpdated -= Record; }
        }
        File.Delete(file);
        Assert.Contains("locked.bin", locked);
    }

    private string locked = "";
    private void Record(object? sender, UPLogger.UPLogString e) => locked += e.LogText;

    [Theory]
    [InlineData(2, "p01-p59-good")]
    [InlineData(3, "t42-good")]
    [InlineData(-1, null)]
    public void The_chosen_controller_of_a_package_is_opened(int choice, string? image)
    {
        string xml = Path.Combine(Repo.Root, "XML");
        var cases = SyntheticBin.Cases(xml);
        string file = Path.Combine(engine.DataFolder, "choice.phz");
        File.WriteAllBytes(file, SyntheticBin.Build(xml, cases.Single(c => c.Name == "phz-two")));
        var before = PhzFile.SelectControllerHandler;
        List<string> offered = [];
        PhzFile.SelectControllerHandler = phz =>
        {
            offered.AddRange(phz.MainControllers.Select(c => $"{c.Id} {c.Type} {c.ModuleType} {c.Osid} {c.Size}"));
            return choice;
        };
        try
        {
            using var opened = new OpenedBin(file);
            // Controller 7 is only a reference without data.
            Assert.Equal(["2 PCM M2 12593358 524288", "3 PCM M3 12593358 720896"], offered);
            if (image == null)
            {
                Assert.Null(opened.Pcm.buf);
                Assert.Contains("No controller selected", opened.Log);
            }
            else
            {
                Assert.Equal(SyntheticBin.Build(xml, cases.Single(c => c.Name == image)), opened.Pcm.buf);
                Assert.Equal(choice, opened.Pcm.PhzControllerId);
            }
        }
        finally { PhzFile.SelectControllerHandler = before; }
    }

    [Fact]
    public void Windows_code_page_is_available_on_every_system()
    {
        Assert.Equal("\u20AC\u00B0", Encoding.GetEncoding(1252).GetString([0x80, 0xB0]));
    }
}
