using System;
using static Helpers;
using static Upatcher;

namespace UniversalPatcher
{
    /// <summary>What the "File info" switches of the Patcher window include.</summary>
    public sealed class FileInfoOptions
    {
        public bool Range { get; init; } = true;
        public bool Size { get; init; } = true;
        /// <summary>The original has this switch too, but its code never looks at it.</summary>
        public bool ExtraInfo { get; init; } = true;
        public bool Checksum1 { get; init; } = true;
        public bool Checksum2 { get; init; } = true;
    }

    /// <summary>
    /// The text about a file which the original's Patcher window writes to its log, line by line the same.
    /// From FrmPatcher.GetFileInfo and ShowFileInfo, without what they do in the window itself.
    /// </summary>
    public static class FileInfoText
    {
        /// <summary>File name, platform and segments, as after opening a file.</summary>
        public static void LogFile(PcmFile pcm, FileInfoOptions options)
        {
            string name = System.IO.Path.GetFileName(pcm.FileName);
            if (pcm.Segments == null || pcm.Segments.Count == 0)
            {
                Logger(Environment.NewLine + name);
                return;
            }
            Logger(Environment.NewLine + name + " (" + pcm.configFile + " (v " + pcm.Segments[0].Version + "))" + Environment.NewLine);
            Logger("Segments:");
            LogSegments(pcm, options);
        }

        /// <summary>The segments only: "Show info for current file".</summary>
        public static void LogSegments(PcmFile pcm, FileInfoOptions options)
        {
            try
            {
                for (int i = 0; i < pcm.Segments.Count; i++)
                    if (!pcm.Segments[i].Hidden && !pcm.Segments[i].Missing)
                        LogSegment(pcm.segmentinfos[i], options);
                if (!options.Checksum1 && !options.Checksum2)
                    return;
                Logger("Checksums:");
                for (int i = 0; i < pcm.Segments.Count; i++)
                    if (!pcm.Segments[i].Missing)
                        LogChecksums(pcm, i, options);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A damaged file can point anywhere. The list on screen says for each segment what is wrong with it.
                LoggerBold(ex.Message);
            }
        }

        private static void LogSegment(SegmentInfo info, FileInfoOptions options)
        {
            Logger(" " + info.Name.PadRight(11), false);
            string pn = info.PN;
            if (pn.Length > 1)
            {
                if (info.Stock == "[stock]")
                    LoggerBold(" PN: " + pn.PadLeft(9), false);
                else
                    Logger(" PN: " + pn.PadLeft(9), false);
            }
            string ver = info.Ver;
            Logger(ver.Length > 1 ? ", Ver: " + ver.PadLeft(4) : "".PadLeft(11), false);
            string number = info.SegNr;
            Logger(number.Length > 0 ? ", Nr: " + number.PadRight(3) : "".PadLeft(9), false);
            if (options.Range)
                Logger("[" + info.Address + "]", false);
            if (options.Size)
                Logger(", Size: " + info.Size, false);
            string extra = options.ExtraInfo ? info.ExtraInfo : "";
            if (!string.IsNullOrEmpty(extra))
                Logger(Environment.NewLine + extra, false);
            Logger("");
        }

        private static void LogChecksums(PcmFile pcm, int i, FileInfoOptions options)
        {
            SegmentConfig config = pcm.Segments[i];
            SegmentInfo info = pcm.segmentinfos[i];
            Logger(" " + info.Name.PadRight(11), false);
            if (config.Eeprom)
                Logger(GmEeprom.HasData(pcm.buf) ? GmEeprom.GetKeyStatus(pcm.buf) : " Eeprom data not found", false);
            if (config.Checksum1Method != CSMethod.None && options.Checksum1)
            {
                if (pcm.segmentAddressDatas[i].CS1Address.Address == uint.MaxValue)
                    Logger(" Checksum1: " + info.CS1Calc, false);
                else if (info.GetCS1() == info.GetCS1Calc())
                    Logger(" Checksum 1: " + info.CS1 + " [OK]", false);
                else
                    Logger(" Checksum 1: " + info.CS1 + ", Calculated: " + info.CS1Calc + " [Fail]", false);
            }
            if (config.Checksum2Method != CSMethod.None && options.Checksum2)
            {
                if (pcm.segmentAddressDatas[i].CS2Address.Address == uint.MaxValue)
                    Logger(" Checksum2: " + info.CS2Calc, false);
                else if (info.GetCS2() == info.GetCS2Calc())
                    Logger(" Checksum 2: " + info.CS2 + " [OK]", false);
                else
                    Logger(" Checksum 2:" + info.CS2 + ", Calculated: " + info.CS2Calc + " [Fail]", false);
            }
            string stock = info.Stock;
            if (stock == "[stock]")
                LoggerBold(" [stock]", false);
            else
                Logger(" " + stock, false);
            Logger("");
        }
    }
}
