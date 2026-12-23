using System;
using System.Diagnostics;
using System.IO;

namespace UniversalPatcher
{
    /// <summary>
    /// The log as an .rtf file that grows while it is switched on. The original's file cannot show paths, braces or accents,
    /// because it does not mark them as RTF needs it, and it loses the last lines when the program crashes.
    /// </summary>
    public sealed class RtfLogFile : IDisposable
    {
        private readonly StreamWriter writer;
        private bool lineIsOpen;
        public string FileName { get; }

        /// <summary>Replaced in tests, which need a disk that is full.</summary>
        internal static Func<string, Stream> Open { get; set; } = name => new FileStream(name, FileMode.Create, FileAccess.Write, FileShare.Read);

        public RtfLogFile(string fileName)
        {
            FileName = fileName;
            writer = new StreamWriter(Open(fileName)) { AutoFlush = true };
            writer.Write(RtfText.Header("Lucida Console", 8));
        }

        /// <summary>A new file in the Log folder with the time in its name, as the original calls it.</summary>
        public static RtfLogFile Create()
        {
            string name = Path.Combine(HostServices.DataRoot, "Log", "universalpatcher_" + DateTime.Now.ToString("yyyyMMdd_HHmm"));
            string free = name + ".rtf";
            for (int i = 2; File.Exists(free); i++)
                free = name + "_" + i + ".rtf";
            return new RtfLogFile(free);
        }

        /// <param name="startsLine">Begins a new line if the last text left one unfinished.</param>
        public void Write(string text, bool bold, bool startsLine)
        {
            if (text == "")
                return;
            lock (writer)
            {
                if (startsLine && lineIsOpen)
                    writer.Write(RtfText.Run("\n", false));
                writer.Write(RtfText.Run(text, bold));
                lineIsOpen = !text.EndsWith("\n", StringComparison.Ordinal);
            }
        }

        public void Dispose()
        {
            lock (writer)
            {
                writer.Write(RtfText.Footer);
                writer.Dispose();
            }
        }
    }

    /// <summary>Passes on what the engine reports with Debug.WriteLine, each line with its time.</summary>
    public sealed class DebugListener : TraceListener
    {
        private readonly Action<string> show;

        /// <param name="show">Called on the thread of whoever reports something.</param>
        public DebugListener(Action<string> show)
        {
            this.show = show;
            Trace.Listeners.Add(this);
        }

        public override void Write(string message) { show(message); }
        public override void WriteLine(string message) { show("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + message + "\r\n"); }

        protected override void Dispose(bool disposing)
        {
            Trace.Listeners.Remove(this);
            base.Dispose(disposing);
        }
    }

    /// <summary>Writes the same to a file: "Create debug log".</summary>
    public sealed class DebugLogFile : IDisposable
    {
        private readonly StreamWriter writer;
        private readonly DebugListener listener;
        public string FileName { get; }

        public DebugLogFile(string fileName)
        {
            FileName = fileName;
            writer = new StreamWriter(fileName) { AutoFlush = true };
            listener = new DebugListener(text =>
            {
                lock (writer)
                    writer.Write(text);
            });
        }

        public void Dispose()
        {
            listener.Dispose();
            lock (writer)
                writer.Dispose();
        }
    }
}
