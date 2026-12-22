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
            var error = Assert.Throws<InvalidOperationException>(() => System.Windows.Forms.MessageBox.Show("Continue?"));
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
    public void Copying_to_the_user_folder_takes_only_data_files_and_keeps_user_edits()
    {
        string program = Path.Combine(engine.DataFolder, "program");
        string user = Path.Combine(engine.DataFolder, "user");
        void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        Write(Path.Combine(program, "XML", "Common", "a.xml"), "original a");
        Write(Path.Combine(program, "XML", "b.xml"), "original b");
        Write(Path.Combine(program, "DB", "cvn.sqlite"), "db");
        Write(Path.Combine(program, "UniversalPatcher.dll"), "program");
        File.SetAttributes(Path.Combine(program, "DB", "cvn.sqlite"), FileAttributes.ReadOnly);
        Write(Path.Combine(user, "XML", "b.xml"), "edited b");

        App.DataFolder.CopyMissing(program, user);

        Assert.Equal("original a", File.ReadAllText(Path.Combine(user, "XML", "Common", "a.xml")));
        Assert.Equal("edited b", File.ReadAllText(Path.Combine(user, "XML", "b.xml")));
        File.AppendAllText(Path.Combine(user, "DB", "cvn.sqlite"), " is writable");
        Assert.False(File.Exists(Path.Combine(user, "UniversalPatcher.dll")));
        File.SetAttributes(Path.Combine(program, "DB", "cvn.sqlite"), FileAttributes.Normal);
    }
}
