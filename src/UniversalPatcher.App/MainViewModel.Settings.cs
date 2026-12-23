using System.Windows.Forms;

namespace UniversalPatcher.App;

// The choices that are stored in universalpatcher.xml.
public sealed partial class MainViewModel
{
    private static UpatcherSettings Settings => Upatcher.AppSettings;

    /// <summary>Changes a setting, stores it and shows what follows from it.</summary>
    internal void Change(Action<UpatcherSettings> change)
    {
        if (StoredSettings.Change(change) is { Length: > 0 } problem)
            Tell(problem);
        ShowSettings();
    }

    /// <summary>Takes over what the settings windows return.</summary>
    internal void UseSettings(UpatcherSettings settings)
    {
        Upatcher.AppSettings = settings;
        string problem = StoredSettings.Change(_ => { });
        if (problem == "")
            Helpers.Logger("Settings saved");
        else
            Tell(problem);
        if (DebugToScreen != settings.DebugOn)
            ListenToDebug(settings.DebugOn);
        ShowSettings();
    }

    /// <summary>The settings were changed, here or in another window.</summary>
    internal void ShowSettings()
    {
        foreach (string name in new[] { nameof(FixWhenSaving), nameof(IsTourist), nameof(IsBasic), nameof(IsAdvanced), nameof(HasCommonFunctions), nameof(RememberWindowSize),
            nameof(AutoRefresh), nameof(DebugToScreen) })
            OnPropertyChanged(name);
    }

    // The original shows more of itself in each mode. "Tourist" can only open and save.
    public bool IsTourist => Settings.WorkingMode == 0;
    public bool IsBasic => Settings.WorkingMode == 1;
    public bool IsAdvanced => Settings.WorkingMode == 2;
    public bool HasCommonFunctions => Settings.WorkingMode > 0;

    /// <summary>Whether checksums are fixed automatically when a file is saved. The original has this among its settings.</summary>
    public bool FixWhenSaving
    {
        get => IsReady && !Settings.DisableAutoFixChecksum;
        set
        {
            if (IsReady && value != FixWhenSaving)
                Change(s => s.DisableAutoFixChecksum = !value);
        }
    }
    partial void OnIsReadyChanged(bool value) => OnPropertyChanged(nameof(FixWhenSaving));

    public bool RememberWindowSize
    {
        get => Settings.MainWindowPersistence;
        set
        {
            if (value != RememberWindowSize)
                Change(s => s.MainWindowPersistence = value);
        }
    }

    /// <summary>Asks "Close patcher?" unless that is switched off.</summary>
    private static bool ConfirmExit() => !Settings.ConfirmProgramExit || HostServices.Ask(new HostQuestion
    {
        Title = "Exit now?", Text = "Close patcher?", Buttons = MessageBoxButtons.YesNo, Icon = MessageBoxIcon.Question
    }) == DialogResult.Yes;
}
