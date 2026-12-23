using System;
using System.Collections.Generic;
using System.IO;

namespace UniversalPatcher
{
    /// <summary>
    /// The points where shared engine code needs something from the running application.
    /// Nothing here has a silent default: if engine code asks a question and no host has been
    /// connected, it throws, so a missing feature is visible instead of quietly doing nothing.
    /// </summary>
    public static class HostServices
    {
        private static string dataRoot;

        /// <summary>Folder holding XML, Tuner, DB, Patches... (the original app's program folder).</summary>
        public static string DataRoot
        {
            get
            {
                if (dataRoot == null)
                    throw new InvalidOperationException("HostServices.DataRoot must be set before engine code runs.");
                return dataRoot;
            }
            set { dataRoot = Path.GetFullPath(value); }
        }

        /// <summary>Asks the user a question. Called from worker threads; the host marshals to its UI thread.</summary>
        public static Func<HostQuestion, System.Windows.Forms.DialogResult> Ask { get; set; }

        /// <summary>Shows a file or folder picker. Returns the chosen paths, empty when cancelled.</summary>
        public static Func<FilePickRequest, IReadOnlyList<string>> PickFiles { get; set; }

        /// <summary>Lets the user tick which definition files to load. Returns null when cancelled.</summary>
        public static Func<DefinitionChoiceRequest, DefinitionChoice> ChooseDefinitions { get; set; }

        /// <summary>Lets the user choose one file of a list. Returns null when cancelled.</summary>
        public static Func<FileChoiceRequest, string> ChooseFile { get; set; }

        /// <summary>Asks what to do when a log profile's PID differs from the master list.</summary>
        public static Func<PidMismatchRequest, PidMismatchChoice> ResolvePidMismatch { get; set; }

        /// <summary>Modifier keys held right now (Shift while opening a bin always shows the definition list).</summary>
        public static Func<System.Windows.Forms.Keys> ModifierKeys { get; set; }

        /// <summary>Progress text while settings load (the original app's splash screen).</summary>
        public static event Action<string> StartupProgress;

        internal static void ReportStartupProgress(string text)
        {
            StartupProgress?.Invoke(text);
        }

        internal static T Required<T>(T service, string name) where T : class
        {
            if (service == null)
                throw new InvalidOperationException("Engine code needs HostServices." + name + ", which the application has not connected.");
            return service;
        }
    }

    public enum FilePickMode { Open, OpenMultiple, Save, Folder }

    public sealed class FilePickRequest
    {
        public FilePickMode Mode { get; init; }
        public string Title { get; init; }
        /// <summary>Windows Forms style: "Description|*.a;*.b|Description|*.*"</summary>
        public string Filter { get; init; } = "";
        public string InitialFolder { get; init; } = "";
        public string FileName { get; init; } = "";
    }

    public sealed class DefinitionChoiceRequest
    {
        public string Title { get; init; }
        public string Prompt { get; init; }
        /// <summary>Tuner configs. When this is empty and duplicates cannot be skipped, the question is about TableSeek files only.</summary>
        public IReadOnlyList<string> TunerFiles { get; init; }
        public IReadOnlyList<string> SelectedTunerFiles { get; init; }
        public IReadOnlyList<string> TableSeekFiles { get; init; }
        public IReadOnlyList<string> SelectedTableSeekFiles { get; init; }
        public bool CanSkipDuplicates { get; init; }
    }

    public sealed class DefinitionChoice
    {
        public List<string> TunerFiles { get; init; } = new List<string>();
        public List<string> TableSeekFiles { get; init; } = new List<string>();
        public bool SkipDuplicates { get; init; }
    }

    public sealed class FileChoiceRequest
    {
        public string Title { get; init; }
        public string Prompt { get; init; }
        public IReadOnlyList<string> Files { get; init; }
        /// <summary>The file selected at first. When it is not in the list, that is the first one.</summary>
        public string SelectedFile { get; init; }
    }

    public sealed class PidMismatchRequest
    {
        public string MasterXml { get; init; }
        public string ProfileXml { get; init; }
    }

    public sealed class PidMismatchChoice
    {
        public DataLogger.PidMisMatch Action { get; init; }
        public bool Remember { get; init; }
    }

    public sealed class HostQuestion
    {
        public string Text { get; init; }
        public string Title { get; init; }
        public System.Windows.Forms.MessageBoxButtons Buttons { get; init; }
        public System.Windows.Forms.MessageBoxIcon Icon { get; init; }
    }
}
