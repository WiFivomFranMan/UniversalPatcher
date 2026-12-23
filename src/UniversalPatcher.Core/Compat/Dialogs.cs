using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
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
    /// <summary>The question which definition files to load. The host shows the lists, what is in them is decided here.</summary>
    public static class ConfigSelectDialog
    {
        public static bool Show(string title, string binName, List<string> tunerFiles, List<string> tunerPre,
            List<string> seekFiles, List<string> seekPre, out List<string> tunerSel, out List<string> seekSel, out bool skipDuplicates)
        {
            DefinitionChoice choice = HostServices.Required(HostServices.ChooseDefinitions, nameof(HostServices.ChooseDefinitions))(
                new DefinitionChoiceRequest
                {
                    Title = title, Prompt = "Select definition files to load for " + binName, CanSkipDuplicates = true,
                    TunerFiles = tunerFiles, SelectedTunerFiles = tunerPre,
                    TableSeekFiles = seekFiles, SelectedTableSeekFiles = seekPre
                });
            tunerSel = choice?.TunerFiles ?? new List<string>();
            seekSel = choice?.TableSeekFiles ?? new List<string>();
            skipDuplicates = choice?.SkipDuplicates ?? true;
            return choice != null;
        }

        /// <summary>What stands above a list, and which files its "Add…" button asks for.</summary>
        public static Header MakeHeader(string text, string initialDir, string dlgTitle)
        {
            return new Header
            {
                Text = text,
                Add = new FilePickRequest
                {
                    Mode = FilePickMode.OpenMultiple, Title = dlgTitle, InitialFolder = initialDir,
                    Filter = "Definition files (*.upx;*.xml)|*.upx;*.xml|All files (*.*)|*.*"
                }
            };
        }

        public static ObservableCollection<Item> MakeList(IEnumerable<string> files, IReadOnlyCollection<string> pre)
        {
            return new ObservableCollection<Item>(files.Select(file => new Item(file, false) { IsChecked = pre != null && pre.Contains(file, StringComparer.OrdinalIgnoreCase) }));
        }

        /// <summary>Ticks files the user picked from disk, and adds those that are not in the list yet.</summary>
        /// <returns>The last of them, or null when there were none.</returns>
        public static Item AddUserFiles(IList<Item> list, IEnumerable<string> files)
        {
            Item item = null;
            foreach (string file in files)
            {
                item = list.FirstOrDefault(i => string.Equals(i.Path, file, StringComparison.OrdinalIgnoreCase));
                if (item == null)
                    list.Add(item = new Item(file, true));
                item.IsChecked = true;
            }
            return item;
        }

        public sealed class Header
        {
            public string Text { get; init; }
            public FilePickRequest Add { get; init; }
        }

        /// <summary>One file of a list.</summary>
        public sealed class Item : INotifyPropertyChanged
        {
            private bool isChecked;
            public event PropertyChangedEventHandler PropertyChanged;

            public Item(string path, bool userAdded)
            {
                Path = path;
                UserAdded = userAdded;
            }

            public string Path { get; }
            public bool UserAdded { get; }
            /// <summary>What the list shows.</summary>
            public string Text { get { return ToString(); } }

            public bool IsChecked
            {
                get { return isChecked; }
                set
                {
                    isChecked = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                }
            }

            public override string ToString()
            {
                string name = System.IO.Path.GetFileName(Path);
                return UserAdded ? name + "   [" + System.IO.Path.GetDirectoryName(Path) + "]" : name;
            }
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

        /// <summary>Lets the user choose one file of a list, or another one from disk. Returns its full path, or null if cancelled.</summary>
        public static string ShowSingle(string title, string prompt, List<string> files, string preselected)
        {
            return HostServices.Required(HostServices.ChooseFile, nameof(HostServices.ChooseFile))(
                new FileChoiceRequest { Title = title, Prompt = prompt, Files = files, SelectedFile = preselected });
        }
    }
}
