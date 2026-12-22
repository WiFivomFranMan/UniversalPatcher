using System;
using System.Collections.Generic;
using System.IO;
using static Upatcher;

namespace UniversalPatcher
{
    public enum ChecksumState
    {
        /// <summary>The platform defines no such checksum for this segment.</summary>
        None,
        Ok,
        Fail,
        /// <summary>Calculated only: the file has no stored value to compare with.</summary>
        NotStored
    }

    public sealed class ChecksumReport
    {
        public ChecksumState State { get; init; }
        public string Stored { get; init; } = "";
        public string Calculated { get; init; } = "";
    }

    /// <summary>One segment as the original Patcher window lists it.</summary>
    public sealed class SegmentReport
    {
        public string Name { get; init; } = "";
        /// <summary>Hidden segments are left out of the segment list but their checksums are still shown.</summary>
        public bool Hidden { get; init; }
        public string PartNumber { get; init; } = "";
        public string Version { get; init; } = "";
        public string SegmentNumber { get; init; } = "";
        public string Address { get; init; } = "";
        public string Size { get; init; } = "";
        public string ExtraInfo { get; init; } = "";
        public string Cvn { get; init; } = "";
        /// <summary>"[stock]", "[modded]", "[n/a]"... or empty when the segment has no CVN.</summary>
        public string Stock { get; init; } = "";
        public string EepromKey { get; init; } = "";
        public ChecksumReport Checksum1 { get; init; } = new ChecksumReport();
        public ChecksumReport Checksum2 { get; init; } = new ChecksumReport();
        /// <summary>Set when part of the segment could not be read.</summary>
        public string Error { get; init; } = "";
    }

    /// <summary>Everything the file info view shows about an opened file.</summary>
    public sealed class BinReport
    {
        public string FileName { get; init; } = "";
        public uint Size { get; init; }
        public string Platform { get; init; } = "";
        public string PlatformVersion { get; init; } = "";
        public string OS { get; init; } = "";
        public bool Recognised { get; init; }
        /// <summary>The file matched a platform (or several), but its definition could not be used. The log has the reason.</summary>
        public bool PlatformFailed { get; init; }
        public IReadOnlyList<SegmentReport> Segments { get; init; } = Array.Empty<SegmentReport>();
        /// <summary>Segments the platform defines but this file does not contain.</summary>
        public IReadOnlyList<string> MissingSegments { get; init; } = Array.Empty<string>();

        public static BinReport Create(PcmFile pcm)
        {
            bool recognised = pcm.Segments != null && pcm.Segments.Count > 0 && pcm.segmentinfos != null;
            if (!recognised)
                return new BinReport { FileName = Path.GetFileName(pcm.FileName), Size = pcm.fsize, PlatformFailed = pcm.configFile != "Unknown" };

            List<SegmentReport> segments = new List<SegmentReport>();
            List<string> missing = new List<string>();
            for (int i = 0; i < pcm.Segments.Count; i++)
            {
                if (pcm.Segments[i].Missing || pcm.segmentinfos[i] == null)
                    missing.Add(pcm.Segments[i].Name);
                else
                    segments.Add(ReadSegment(pcm, i));
            }
            return new BinReport
            {
                FileName = Path.GetFileName(pcm.FileName),
                Size = pcm.fsize,
                Platform = pcm.configFile,
                PlatformVersion = pcm.Segments[0].Version,
                OS = pcm.OS,
                Recognised = true,
                Segments = segments,
                MissingSegments = missing
            };
        }

        private static SegmentReport ReadSegment(PcmFile pcm, int i)
        {
            SegmentConfig config = pcm.Segments[i];
            SegmentInfo info = pcm.segmentinfos[i];
            string error = "";
            T Read<T>(Func<T> get, T fallback)
            {
                try
                {
                    return get();
                }
                catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or NullReferenceException or OverflowException or FormatException)
                {
                    // A damaged file can point anywhere. Show what is readable and say what is not.
                    if (error == "")
                        error = ex.Message;
                    return fallback;
                }
            }

            ChecksumReport none = new ChecksumReport();
            return new SegmentReport
            {
                Name = config.Name,
                Hidden = config.Hidden,
                PartNumber = Read(() => info.PN, "").Trim(),
                Version = Read(() => info.Ver, "").Trim(),
                SegmentNumber = Read(() => info.SegNr, "").Trim(),
                Address = Read(() => info.Address, ""),
                Size = Read(() => info.Size, ""),
                ExtraInfo = Read(() => info.ExtraInfo, ""),
                Cvn = Read(() => info.cvn, ""),
                Stock = Read(() => info.Stock, ""),
                EepromKey = config.Eeprom ? Read(() => GmEeprom.GetKeyStatus(pcm.buf), "").Trim() : "",
                Checksum1 = Read(() => Checksum(config.Checksum1Method, pcm.segmentAddressDatas[i].CS1Address,
                    info.GetCS1, info.GetCS1Calc, () => info.CS1, () => info.CS1Calc), none),
                Checksum2 = Read(() => Checksum(config.Checksum2Method, pcm.segmentAddressDatas[i].CS2Address,
                    info.GetCS2, info.GetCS2Calc, () => info.CS2, () => info.CS2Calc), none),
                Error = error
            };
        }

        private static ChecksumReport Checksum(CSMethod method, AddressData address, Func<ulong> stored, Func<ulong> calculated,
            Func<string> storedText, Func<string> calculatedText)
        {
            if (method == CSMethod.None)
                return new ChecksumReport();
            if (address.Address == uint.MaxValue)
                return new ChecksumReport { State = ChecksumState.NotStored, Calculated = calculatedText() };
            return new ChecksumReport
            {
                State = stored() == calculated() ? ChecksumState.Ok : ChecksumState.Fail,
                Stored = storedText(),
                Calculated = calculatedText()
            };
        }
    }
}
