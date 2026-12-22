using System;
using System.IO;
using System.Linq;
using static Helpers;

namespace UniversalPatcher
{
    /// <summary>Writing an opened file, and finding out whether that worked.</summary>
    public static class BinFile
    {
        /// <summary>
        /// Saves the way the original does, then reads the file back. The original writes "Done" to its log in any case.
        /// </summary>
        /// <returns>True when the file holds what is open now. Otherwise the log has the reason.</returns>
        public static bool Save(PcmFile pcm, string target)
        {
            pcm.SaveBin(target);
            if (pcm.SaveError != null)
                return false;
            if (!IsModified(pcm))
                return true;
            LoggerBold(Path.GetFileName(target) + " was written, but reading it back gives different data. Do not use it.");
            return false;
        }

        /// <summary>
        /// Whether the opened image differs from its file. Like PcmFile.BufModified, except that a .cal is only compared
        /// where it can hold data: most of them leave out the boot block, so there the two always differ.
        /// </summary>
        public static bool IsModified(PcmFile pcm)
        {
            if (pcm.TcCal == null || !File.Exists(pcm.FileName) || !CalImageFile.IsCalFile(pcm.FileName))
                return pcm.BufModified();
            CalImageFile.Load(pcm.FileName, out byte[] stored);
            CalImageFile.ImageLayout layout = pcm.TcCal.Layout;
            return stored.Length != pcm.buf.Length || !layout.FromFlash(stored).SequenceEqual(layout.FromFlash(pcm.buf));
        }
    }
}
