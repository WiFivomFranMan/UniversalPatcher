using Avalonia.Controls;
using Avalonia.Interactivity;

namespace UniversalPatcher.App;

/// <summary>The small window to choose what to work with, how much of it to show, and what opens the next time.</summary>
public sealed partial class LauncherWindow : Window
{
    /// <summary>Opens the other windows of the program.</summary>
    internal Shell? Shell { get; init; }

    public LauncherWindow()
    {
        InitializeComponent();
        // The Patcher window can change the same settings.
        Activated += (_, _) => ShowSettings();
        ShowSettings();
    }

    private void ShowSettings()
    {
        UpatcherSettings settings = Upatcher.AppSettings;
        TouristMode.IsChecked = settings.WorkingMode == 0;
        BasicMode.IsChecked = settings.WorkingMode == 1;
        AdvancedMode.IsChecked = settings.WorkingMode == 2;
        StartLauncher.IsChecked = settings.OpenInStartup == UpatcherSettings.StartupUtil.Launcher;
        StartPatcher.IsChecked = settings.OpenInStartup == UpatcherSettings.StartupUtil.Patcher;
    }

    internal void Tell(string problem) => (ProblemText.Text, ProblemText.IsVisible) = (problem, problem != "");

    private void Change(Action<UpatcherSettings> change)
    {
        Tell(StoredSettings.Change(change));
        Shell?.Patcher?.ViewModel.ShowSettings();
    }

    private void OnModeClick(object? sender, RoutedEventArgs e) =>
        Change(s => s.WorkingMode = sender == TouristMode ? 0 : sender == BasicMode ? 1 : 2);

    private void OnStartClick(object? sender, RoutedEventArgs e) =>
        Change(s => s.OpenInStartup = sender == StartPatcher ? UpatcherSettings.StartupUtil.Patcher : UpatcherSettings.StartupUtil.Launcher);

    private void OnPatcherClick(object? sender, RoutedEventArgs e) => Shell?.ShowPatcher([]);
    private async void OnAboutClick(object? sender, RoutedEventArgs e) => await AboutWindow.ShowAsync(this);

    private async void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (await MoreSettingsWindow.AskAsync(this, Upatcher.AppSettings) is not { } changed)
            return;
        Upatcher.AppSettings = changed;
        Change(_ => { });
        ShowSettings();
    }
}
