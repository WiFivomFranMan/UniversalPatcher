using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace UniversalPatcher.App;

/// <summary>Pages on the web, shown in the user's own browser.</summary>
public static class Links
{
    public const string Homepage = "https://universalpatcher.net/";
    public const string Support = "https://universalpatcher.net/support-the-project/";

    /// <summary>Hands an address to the system. Replaced in tests, which must not open a browser.</summary>
    internal static Func<TopLevel, Uri, Task<bool>> Launch { get; set; } = (from, address) => from.Launcher.LaunchUriAsync(address);

    /// <summary>Opens a page. When the system cannot do that, a message shows the address.</summary>
    public static async Task OpenAsync(TopLevel from, string address)
    {
        string reason = "";
        try
        {
            if (await Launch(from, new Uri(address)))
                return;
        }
        catch (Exception ex)
        {
            reason = " (" + ex.Message.TrimEnd('.') + ")";
        }
        var message = new AddressWindow("This page could not be opened" + reason + ". You can copy its address and open it in your browser:", address);
        if (from is Window owner)
            await message.ShowDialog(owner);
        else    // A menu, for example, cannot own a window.
            message.Show();
    }

    private sealed class AddressWindow : Window
    {
        public AddressWindow(string text, string address)
        {
            Title = "Universal Patcher";
            (Width, SizeToContent, CanResize) = (480, SizeToContent.Height, false);
            (WindowStartupLocation, ShowInTaskbar) = (WindowStartupLocation.CenterOwner, false);
            var box = new TextBox { Name = "AddressBox", Text = address, IsReadOnly = true, ClearSelectionOnLostFocus = false };
            var ok = new Button { Name = "OkButton", Content = "OK", IsDefault = true, IsCancel = true, Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Right };
            ok.Click += (_, _) => Close();
            Content = new StackPanel { Margin = new Thickness(20), Spacing = 16, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, box, ok } };
            Opened += (_, _) =>
            {
                box.Focus();
                box.SelectAll();
            };
        }
    }
}
