using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UniversalPatcher;

// Cross-platform versions of the engine's file pickers, with the same names and folder memory as
// the originals. The window itself is supplied by the running application through HostServices.
// One difference: picking several bins starts in the last bin folder. The original looks that folder
// up under the generated filter text, which is never stored, so it starts nowhere in particular.
public static partial class Helpers
{
    public static List<string> SelectMultipleFiles(string Title = "Select files", string Filter = "", string defaultFile = "")
    {
        return Pick(FilePickMode.OpenMultiple, Title, Filter, defaultFile);
    }

    public static string SelectFile(string Title = "Select file", string Filter = "", string defaultFile = "")
    {
        return Remember(Filter, Pick(FilePickMode.Open, Title, Filter, defaultFile));
    }

    public static string SelectSaveFile(string Filter = "", string defaultFileName = "")
    {
        return Remember(Filter, Pick(FilePickMode.Save, "Save to file", Filter, defaultFileName));
    }

    public static string SelectFolder(string Title, string defaultFolder = "")
    {
        FilePickRequest request = new FilePickRequest { Mode = FilePickMode.Folder, Title = Title, InitialFolder = defaultFolder };
        return HostServices.Required(HostServices.PickFiles, nameof(HostServices.PickFiles))(request).FirstOrDefault() ?? "";
    }

    private static List<string> Pick(FilePickMode mode, string title, string filter, string defaultFile)
    {
        string folder = string.IsNullOrEmpty(defaultFile) ? GetLastFolder(filter) : Path.GetDirectoryName(defaultFile);
        FilePickRequest request = new FilePickRequest
        {
            Mode = mode,
            Title = title,
            Filter = filter == "" || filter == BinFilter ? GenerateFilter() : filter,
            InitialFolder = folder ?? "",
            FileName = Path.GetFileName(defaultFile) ?? ""
        };
        return HostServices.Required(HostServices.PickFiles, nameof(HostServices.PickFiles))(request).ToList();
    }

    private static string Remember(string filter, List<string> picked)
    {
        if (picked.Count == 0)
            return "";
        SetLastFolder(filter, Path.GetDirectoryName(picked[0]));
        return picked[0];
    }
}

namespace UniversalPatcher
{
    public static class ConfigSelectDialog
    {
        public static bool Show(string title, string binName, List<string> tunerFiles, List<string> tunerPre,
            List<string> seekFiles, List<string> seekPre, out List<string> tunerSel, out List<string> seekSel, out bool skipDuplicates)
        {
            DefinitionChoice choice = HostServices.Required(HostServices.ChooseDefinitions, nameof(HostServices.ChooseDefinitions))(
                new DefinitionChoiceRequest
                {
                    Title = title, Prompt = binName, CanSkipDuplicates = true,
                    TunerFiles = tunerFiles, SelectedTunerFiles = tunerPre,
                    TableSeekFiles = seekFiles, SelectedTableSeekFiles = seekPre
                });
            tunerSel = choice?.TunerFiles ?? new List<string>();
            seekSel = choice?.TableSeekFiles ?? new List<string>();
            skipDuplicates = choice?.SkipDuplicates ?? false;
            return choice != null;
        }
    }

    public static class FileSelectDialog
    {
        /// <summary>Returns the selected full paths, or null if cancelled.</summary>
        public static List<string> Show(string title, string prompt, List<string> files, List<string> preselected)
        {
            return HostServices.Required(HostServices.ChooseDefinitions, nameof(HostServices.ChooseDefinitions))(
                new DefinitionChoiceRequest
                {
                    Title = title, Prompt = prompt,
                    TunerFiles = Array.Empty<string>(), SelectedTunerFiles = Array.Empty<string>(),
                    TableSeekFiles = files, SelectedTableSeekFiles = preselected
                })?.TableSeekFiles;
        }
    }
}
