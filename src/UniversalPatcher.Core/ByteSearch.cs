using System;
using System.Linq;
using System.Text;
using static Helpers;

namespace UniversalPatcher
{
    /// <summary>
    /// "Custom search" of the Patcher window: finds bytes such as "4E 75 * FF" (* is any byte) and writes where they are to the log,
    /// with five bytes around them. The original takes an unreadable byte for 00 and an unreadable start address for 0. Here both are errors.
    /// </summary>
    public sealed class ByteSearch
    {
        private uint last;
        private PcmFile searched;

        /// <returns>The address, or null when the bytes were not found.</returns>
        public uint? Find(PcmFile pcm, string bytes, string startAddress)
        {
            string[] parts = Parse(bytes);
            uint address = Search(pcm, parts, Start(startAddress));
            if (address == uint.MaxValue)
            {
                Logger("Not found");
                return null;
            }
            Show(pcm, address, parts.Length);
            return address;
        }

        /// <summary>Goes on behind the last place that was found in this file.</summary>
        public uint? FindNext(PcmFile pcm, string bytes, string startAddress)
        {
            return Find(pcm, bytes, pcm == searched ? (last + 1).ToString("X") : startAddress);
        }

        /// <param name="stopped">Whether <paramref name="stop"/> ended the search before the end of the file.</param>
        /// <returns>How many were found until then.</returns>
        public int FindAll(PcmFile pcm, string bytes, string startAddress, Func<bool> stop, out bool stopped)
        {
            stopped = false;
            string[] parts = Parse(bytes);
            int found = 0;
            for (uint start = Start(startAddress); !stop(); start = last + 1)
            {
                uint address = Search(pcm, parts, start);
                if (address == uint.MaxValue)
                {
                    Logger("Done");
                    return found;
                }
                Show(pcm, address, parts.Length);
                found++;
            }
            stopped = true;
            Logger("Stopped");
            return found;
        }

        private static uint Search(PcmFile pcm, string[] parts, uint start)
        {
            return Upatcher.SearchBytes(pcm, string.Join(" ", parts), start, pcm.fsize);
        }

        private void Show(PcmFile pcm, uint address, int length)
        {
            (last, searched) = (address, pcm);
            uint end = address + (uint)length;
            string Bytes(uint from, uint to)
            {
                StringBuilder text = new StringBuilder();
                for (uint a = from; a < to; a++)
                    text.Append(pcm.buf[a].ToString("X2")).Append(' ');
                return text.ToString();
            }
            Logger("Found at address: " + address.ToString("X"));
            Logger(Bytes(address > 5 ? address - 5 : 0, address), false);
            LoggerBold(Bytes(address, end), false);
            Logger(Bytes(end, Math.Min(end + 5, pcm.fsize)));
        }

        private static string[] Parse(string bytes)
        {
            string[] parts = bytes.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                throw new FormatException("Enter the bytes to search for, such as 4E 75 * FF.");
            string wrong = parts.FirstOrDefault(p => p != "*" && !HexToByte(p, out _));
            if (wrong != null)
                throw new FormatException(wrong + " is not a byte. Use two hex digits for each byte, or * for any byte, separated by spaces.");
            return parts;
        }

        private static uint Start(string address)
        {
            if (address.Trim() == "")
                return 0;
            if (!HexToUint(address, out uint start))
                throw new FormatException("The start address " + address.Trim() + " is not a hex number.");
            return start;
        }
    }
}
