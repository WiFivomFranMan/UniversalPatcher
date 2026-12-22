using System.Buffers.Binary;
using System.Data;
using System.IO.Compression;
using System.Text;
using System.Web.Script.Serialization;
using Xunit;

namespace UniversalPatcher.Tests;

[Collection(EngineCollection.Name)]
public sealed class EngineTests(EngineFixture engine)
{
    [Fact]
    public void Startup_loads_every_definition_file_without_errors()
    {
        Assert.NotEmpty(Upatcher.DetectRules);
        Assert.NotEmpty(Upatcher.OBD2Codes);
        Assert.DoesNotContain(engine.StartupLog, line => line.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Contains("Cannot"));
        Assert.Contains(engine.StartupLog, line => line.Contains("Done"));
    }

    [Fact]
    public void Stock_database_has_all_rows_in_the_original_order()
    {
        Assert.Equal(19606, Upatcher.cvnDB.stockCvn.Rows.Count);
        Assert.Equal(33483, Upatcher.cvnDB.refCvn.Rows.Count);
        Assert.Equal("15064134", Upatcher.cvnDB.stockCvn.Rows[0]["pn"]);
        Assert.Equal("12596337", Upatcher.cvnDB.refCvn.Rows[0]["pn"]);
    }

    [Fact]
    public void Adding_a_stock_cvn_survives_a_reload()
    {
        // Its own instance and a restored file, so the other tests see the database as shipped.
        string database = Path.Combine(engine.DataFolder, "DB", "cvn.sqlite");
        byte[] shipped = File.ReadAllBytes(database);
        try
        {
            AddAndReload();
        }
        finally { File.WriteAllBytes(database, shipped); }
    }

    private static void AddAndReload()
    {
        var added = new CvnDB();
        added.LoadDB();
        added.AddtoStock(new Upatcher.CVN { PN = "99999991", cvn = "ABCD", SegmentNr = "3", Ver = "ZZ", XmlFile = "test.xml" });
        Assert.Equal(19607, added.stockCvn.Rows.Count);

        var reloaded = new CvnDB();
        reloaded.LoadDB();
        DataRow row = Assert.Single(reloaded.stockCvn.Select("pn = '99999991'"));
        Assert.Equal("ABCD", row["cvn"]);
        Assert.Equal("ABCD", reloaded.GetStockCvn("99999991", "ZZ", "3"));

        row["alternatexml"] = "other.xml";
        reloaded.SaveAlternateXml(row);
        var again = new CvnDB();
        again.LoadDB();
        Assert.Equal("other.xml", again.stockCvn.Select("pn = '99999991'")[0]["alternatexml"]);
    }

    [Fact]
    public void Settings_round_trip_through_the_original_file_format()
    {
        var settings = new UpatcherSettings { LoggerStartKey = System.Windows.Forms.Keys.F7 };
        settings.Save();
        string xml = File.ReadAllText(Path.Combine(engine.DataFolder, "universalpatcher.xml"));
        Assert.Contains("<LoggerStartKey>F7</LoggerStartKey>", xml);
        Assert.Contains("<LoggerGraphicsColorPalette>BrightPastel</LoggerGraphicsColorPalette>", xml);
        Assert.Contains("<FontFamily>Consolas</FontFamily>", xml);
        File.Delete(Path.Combine(engine.DataFolder, "universalpatcher.xml"));
    }

    [Fact]
    public void Phz_package_round_trips_and_keeps_other_entries()
    {
        string file = Path.Combine(engine.DataFolder, "test.phz");
        byte[] image = Encoding.ASCII.GetBytes("first image");
        PhzFile.CreateNew(file, image, "12345");
        using (ZipArchive zip = System.IO.Compression.ZipFile.Open(file, ZipArchiveMode.Update))
        using (var writer = new StreamWriter(zip.CreateEntry("1/extra.txt").Open()))
            writer.Write("keep me");

        PhzFile phz = PhzFile.Load(file);
        Assert.Equal(1, phz.ChooseController());
        Assert.Equal(image, phz.ReadMainImage(1));

        byte[] changed = Encoding.ASCII.GetBytes("a different image");
        phz.SaveMainImage(file, 1, changed, "12345");
        Assert.Equal(changed, PhzFile.Load(file).ReadMainImage(1));
        using ZipArchive result = System.IO.Compression.ZipFile.OpenRead(file);
        using var reader = new StreamReader(result.GetEntry("1/extra.txt")!.Open());
        Assert.Equal("keep me", reader.ReadToEnd());
    }

    [Fact]
    public void Json_numbers_get_the_types_the_original_serializer_gave()
    {
        var parsed = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(
            """{"i":1,"l":5000000000,"d":1.5,"s":"x","b":true,"n":null,"a":[1,{"k":2}]}""");
        Assert.IsType<int>(parsed["i"]);
        Assert.IsType<long>(parsed["l"]);
        Assert.IsType<decimal>(parsed["d"]);
        Assert.Equal(true, parsed["b"]);
        Assert.Null(parsed["n"]);
        var array = Assert.IsType<object[]>(parsed["a"]);
        Assert.Equal(2, ((Dictionary<string, object>)array[1])["k"]);
    }

    [Fact]
    public void Commands_written_inside_debug_calls_are_compiled_in_every_configuration()
    {
        // Elm327Device.Initialize sends "AT Z" and others as an argument of Debug.WriteLine.
        var initialize = typeof(Elm327Device).GetMethod("Initialize", [typeof(int), typeof(J2534InitParameters)])!;
        byte[] il = initialize.GetMethodBody()!.GetILAsByteArray()!;
        var strings = new List<string>();
        for (int i = 0; i + 4 < il.Length; i++)
        {
            // 0x72 is ldstr; its operand is a string token (0x70......).
            if (il[i] == 0x72 && il[i + 4] == 0x70)
                strings.Add(initialize.Module.ResolveString(BitConverter.ToInt32(il, i + 1)));
        }
        Assert.Contains("AT Z", strings);
        Assert.Contains("AT E0", strings);
    }

    [Fact]
    public void A_question_without_a_connected_window_fails_loudly()
    {
        var ask = HostServices.Ask;
        HostServices.Ask = null;
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => System.Windows.Forms.MessageBox.Show("Continue?", "Question", System.Windows.Forms.MessageBoxButtons.YesNo));
            Assert.Contains("Ask", error.Message);
        }
        finally { HostServices.Ask = ask; }
    }

    [Fact]
    public void Data_folder_is_the_program_folder_when_it_is_writable()
    {
        Assert.Equal(engine.DataFolder, App.DataFolder.Locate(engine.DataFolder, "unused"));
    }

    [Fact]
    public void User_folder_gets_new_data_files_but_keeps_what_was_changed_there()
    {
        string root = Path.Combine(engine.DataFolder, "installs"), program = Path.Combine(root, "program"), user = Path.Combine(root, "user");
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        string User(string name) => File.ReadAllText(Path.Combine(user, "XML", name));
        Write(Path.Combine(program, "XML", "Common", "a.xml"), "a 1");
        Write(Path.Combine(program, "XML", "b.xml"), "b 1");
        Write(Path.Combine(program, "XML", "c.xml"), "c 1");
        Write(Path.Combine(program, "DB", "cvn.sqlite"), "db");
        Write(Path.Combine(program, "UniversalPatcher.dll"), "program");
        File.SetAttributes(Path.Combine(program, "DB", "cvn.sqlite"), FileAttributes.ReadOnly);
        Write(Path.Combine(user, "XML", "c.xml"), "c of the user");
        Write(Path.Combine(user, "XML", "b.xml.copying"), "a copy that was cut short");

        // The first start copies everything the user does not have.
        Assert.Equal([Path.Combine("XML", "c.xml")], App.DataFolder.Update(program, user));
        Assert.Equal(("a 1", "b 1", "c of the user"), (User(Path.Combine("Common", "a.xml")), User("b.xml"), User("c.xml")));
        File.AppendAllText(Path.Combine(user, "DB", "cvn.sqlite"), " is writable");
        Assert.False(File.Exists(Path.Combine(user, "UniversalPatcher.dll")));
        Assert.Empty(Directory.GetFiles(user, "*.copying", SearchOption.AllDirectories));

        // Nothing new: nothing is touched, and what was said once is not repeated.
        Assert.Empty(App.DataFolder.Update(program, user));

        // A newer program: files nobody changed are replaced, changed ones are kept and named.
        Write(Path.Combine(user, "XML", "b.xml"), "b edited here");
        Write(Path.Combine(program, "XML", "Common", "a.xml"), "a version 2");
        Write(Path.Combine(program, "XML", "b.xml"), "b version 2");
        Write(Path.Combine(program, "XML", "new.xml"), "new");
        Assert.Equal([Path.Combine("XML", "b.xml")], App.DataFolder.Update(program, user));
        Assert.Equal(("a version 2", "b edited here", "new"), (User(Path.Combine("Common", "a.xml")), User("b.xml"), User("new.xml")));
        Assert.Equal("db is writable", File.ReadAllText(Path.Combine(user, "DB", "cvn.sqlite")));

        // The first preview kept no record. Its untouched files are recognised by their contents and updated later.
        File.Delete(Path.Combine(user, "installed-files.txt"));
        Assert.Equal(new[] { Path.Combine("XML", "b.xml"), Path.Combine("XML", "c.xml"), Path.Combine("DB", "cvn.sqlite") }.Order(),
            App.DataFolder.Update(program, user).Order());

        // And once more, so the record written above is good for the next version too.
        Write(Path.Combine(program, "XML", "Common", "a.xml"), "a version three");
        Assert.Empty(App.DataFolder.Update(program, user));
        Assert.Equal("a version three", User(Path.Combine("Common", "a.xml")));

        File.SetAttributes(Path.Combine(program, "DB", "cvn.sqlite"), FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    [Fact]
    public void A_missing_home_folder_is_an_error_and_not_a_folder_next_to_the_shell()
    {
        string readOnly = Path.Combine(engine.DataFolder, "does-not-exist");
        Assert.Throws<DirectoryNotFoundException>(() => App.DataFolder.Locate(readOnly, ""));
        Assert.Throws<DirectoryNotFoundException>(() => App.DataFolder.Locate(readOnly, "UniversalPatcher"));
    }

    /// <summary>
    /// Pointers in a damaged file can say anything. The original then reports a failed checksum; the new
    /// program has to come to the same result without reserving gigabytes first.
    /// </summary>
    [Theory]
    [InlineData("p01-p59-good", 0x510, 0x7FF00000u)]
    [InlineData("p01-p59-good", 0x510, 0xFFFFFFF0u)]
    [InlineData("e38-good", 0x10024, 0x00300000u)]
    [InlineData("v6-98-05-good", V6CalibrationStartAt, 0x60000000u)]
    [InlineData("v6-98-05-good", V6CalibrationStartAt, 0xF0000000u)]
    [InlineData("v6-98-05-good", V6CalibrationStartAt, 0x00000004u)]
    public void Wild_pointers_do_not_reserve_memory(string name, int address, uint pointer)
    {
        byte[] data;
        using (var good = engine.OpenSynthetic(name))
            data = File.ReadAllBytes(good.Path);
        if (name.StartsWith("v6"))
            PutV6Code(data, 0x60000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(address), pointer);
        using var opened = OpenDamaged(data, out long used);
        var report = BinReport.Create(opened.Pcm);
        Assert.True(used < 500_000_000, $"{used:N0} bytes were allocated");
        Assert.Equal(data.Length, (int)report.Size);
        if (name.StartsWith("v6"))
            Assert.True(string.IsNullOrEmpty(opened.Pcm.v6OSCrc));
    }

    private OpenedBin OpenDamaged(byte[] data, out long allocated)
    {
        string file = Path.Combine(engine.DataFolder, "bins", "damaged.bin");
        File.WriteAllBytes(file, data);
        long before = GC.GetTotalAllocatedBytes();
        var opened = new OpenedBin(file);
        allocated = GC.GetTotalAllocatedBytes() - before;
        return opened;
    }

    /// <summary>The program code by which the engine finds where a 512 kB V6 file stores the start of its calibration.</summary>
    private static void PutV6Code(byte[] data, uint calibrationStart)
    {
        Convert.FromHexString("B0B9000000006508B0B9000000006310B0B90000A000652C").CopyTo(data, 0x9000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(V6CalibrationStartAt), calibrationStart);
    }
    private const int V6CalibrationStartAt = 0xA000;

    [Theory]
    [InlineData(0x60000u)]
    [InlineData(0x80000u)]
    public void V6_program_CRC_covers_everything_before_the_calibration(uint calibrationStart)
    {
        byte[] data;
        using (var good = engine.OpenSynthetic("v6-98-05-good"))
            data = File.ReadAllBytes(good.Path);
        PutV6Code(data, calibrationStart);
        using var opened = OpenDamaged(data, out _);
        Assert.Equal(calibrationStart.ToString("X4"), opened.Pcm.v6CalStart);

        // The same CRC as in a zip file, calculated by .NET.
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        using (var entry = archive.CreateEntry("x").Open())
        {
            entry.Write(data, 0, 0x4000);
            entry.Write(data, 0x8000, (int)calibrationStart - 0x8000);
        }
        using var written = new ZipArchive(zip);
        Assert.Equal(written.Entries[0].Crc32.ToString("X8"), opened.Pcm.v6OSCrc);
    }
}
