using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniversalPatcher;

public partial class Upatcher
{
    /// <summary>What the Logger window publishes to engine code: the bin PIDs are searched from.</summary>
    public sealed class LoggerSession
    {
        public PcmFile PCM { get; set; }
    }
    public static LoggerSession frmlogger = new LoggerSession();

    /// <summary>
    /// Reads universalpatcher.xml, or starts with the standard settings when there is none.
    /// Comes before everything else, because the settings say which window opens. Needs HostServices.DataRoot.
    /// </summary>
    /// <returns>Why the standard settings are used although there is a file, or "".</returns>
    public static string LoadSettings()
    {
        AppSettings = new UpatcherSettings();
        string file = Path.Combine(HostServices.DataRoot, "universalpatcher.xml");
        if (!File.Exists(file))
            return "";
        try
        {
            using (StreamReader reader = new StreamReader(file))
                AppSettings = (UpatcherSettings)new System.Xml.Serialization.XmlSerializer(typeof(UpatcherSettings)).Deserialize(reader);
            return "";
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
        {
            string problem = "Your settings could not be read, so the standard ones are used: " + (ex.InnerException ?? ex).Message;
            // The next change of a setting writes over the file.
            string copy = file + ".unreadable";
            try
            {
                File.Copy(file, copy, true);
                return problem + " The old settings file was kept as " + copy + ".";
            }
            catch (Exception ex2) when (ex2 is IOException || ex2 is UnauthorizedAccessException)
            {
                return problem + " No copy of the old settings file could be made: " + ex2.Message;
            }
        }
    }

    /// <summary>
    /// The engine half of the original Startup(): XML index, working folders and the databases.
    /// Call off the UI thread, after LoadSettings. Throws when bins cannot be recognised at all.
    /// </summary>
    /// <returns>What else could not be loaded, or "" when everything was. The log has the reasons.</returns>
    public static string InitializeEngine()
    {
        // .NET Framework has the Windows code pages (Hc11Axis reads files in 1252) built in.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        parser = new MathParserTK.MathParser();
        savingMath = new SavingMath();
        BadChkFileList = new List<StaticSegmentInfo>();
        SegmentList = new List<StaticSegmentInfo>();
        tableSeeks = new List<TableSeek>();
        segmentSeeks = new List<SegmentSeek>();
        RedoLog = new List<ReDo>();
        if (AppSettings == null)
            LoadSettings();

        if (!Directory.Exists(XmlPaths.Root))
            throw new DirectoryNotFoundException("Universal Patcher's data files were not found in " + HostServices.DataRoot + ".");
        XmlPaths.Rebuild();
        XmlPaths.CleanupRootDuplicates(AppSettings.XmlRootCleanup, mode => { AppSettings.XmlRootCleanup = mode; AppSettings.Save(); });
        foreach (string folder in new[] { "Patches", "Segments", "Log", "Tuner", "Histogram", "ChecksumSearch", "TuneSessions",
            "Logger/Log", "Logger/Profiles", "Logger/DisplayProfiles", "Logger/J2534Profiles", "Logger/ospids",
            "Logger/Dashboard", "Logger/LogConverter", "XML/TunerColumns" })
        {
            Directory.CreateDirectory(Path.Combine(HostServices.DataRoot, folder));
        }

        // LoadSettingFiles logs its errors and carries on, so check what it achieved.
        bool finished = false;
        void Watch(string text) { finished |= text == "Done"; }
        HostServices.StartupProgress += Watch;
        try { LoadSettingFiles(); }
        finally { HostServices.StartupProgress -= Watch; }
        if (DetectRules == null || DetectRules.Count == 0)
            throw new InvalidDataException("The list of platforms (autodetect.xml) could not be loaded.");
        if (!finished)
            return "some definitions could not be loaded.";
        if (cvnDB.stockCvn == null || cvnDB.stockCvn.Rows.Count == 0 || cvnDB.refCvn == null || cvnDB.refCvn.Rows.Count == 0)
            return "the list of stock files could not be loaded.";
        return "";
    }
}
