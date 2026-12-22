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
    /// The engine half of the original Startup(): settings, XML index, working folders and the databases.
    /// Call once, off the UI thread, after setting HostServices.DataRoot. Throws when bins cannot be recognised at all.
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
        LoadAppSettings();

        if (!Directory.Exists(XmlPaths.Root))
            throw new DirectoryNotFoundException("Universal Patcher's data files were not found in " + HostServices.DataRoot + ".");
        XmlPaths.Rebuild();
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
