using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace UniversalPatcher.App;

/// <summary>Name, version and makers of the program. The texts are set in the project file.</summary>
public sealed partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        Assembly program = typeof(AboutWindow).Assembly;
        Title = "About " + program.GetCustomAttribute<AssemblyTitleAttribute>()?.Title;
        ProductText.Text = program.GetCustomAttribute<AssemblyProductAttribute>()?.Product;
        VersionText.Text = "Version " + program.GetName().Version?.ToString(3);
        CopyrightText.Text = program.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        CompanyText.Text = program.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
        DescriptionText.Text = program.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description;
    }

    public static Task ShowAsync(Window owner) => new AboutWindow().ShowDialog(owner);

    private async void OnHomepageClick(object? sender, RoutedEventArgs e) => await Links.OpenAsync(this, Links.Homepage);
    private async void OnSupportClick(object? sender, RoutedEventArgs e) => await Links.OpenAsync(this, Links.Support);
    private void OnOkClick(object? sender, RoutedEventArgs e) => Close();
}
