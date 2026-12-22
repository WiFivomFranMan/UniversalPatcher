using System;
using System.Collections.Generic;
using System.IO;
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
    /// Call once, off the UI thread, after setting HostServices.DataRoot.
    /// </summary>
    public static void InitializeEngine()
    {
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
        LoadSettingFiles();
    }
}
