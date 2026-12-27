using Microsoft.UI.Xaml.Controls;
using WarThunderChatTranslator.Pages;

namespace WarThunderChatTranslator;

public sealed partial class ShellPage : Page
{
    public ShellPage()
    {
        InitializeComponent();
        navigationView.SelectionChanged += Navigate;
        navigationView.SelectedItem = navigationView.MenuItems[0];
    }

    private void ToggleOverlay(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender,
        Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args)
    {
        if (FloatWindow.FloatWindowController.Instance is { } controller)
        {
            controller.SetEnabled(!controller.Enabled);
            args.Handled = true;
        }
    }

    private void Navigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = (args.SelectedItem as NavigationViewItem)?.Tag as string;
        var target = page switch
        {
            nameof(StatusPage) => typeof(StatusPage),
            nameof(APIPage) => typeof(APIPage),
            nameof(DictionaryPage) => typeof(DictionaryPage),
            nameof(TestPage) => typeof(TestPage),
            nameof(LocationPage) => typeof(LocationPage),
            nameof(FontPage) => typeof(FontPage),
            nameof(InteractPage) => typeof(InteractPage),
            nameof(NetworkPage) => typeof(NetworkPage),
            nameof(ThemePage) => typeof(ThemePage),
            nameof(UpdatePage) => typeof(UpdatePage),
            nameof(AboutPage) => typeof(AboutPage),
            _ => null
        };
        if (target != null && target != shellFrame.CurrentSourcePageType)
        {
            shellFrame.Navigate(target);
            shellFrame.BackStack.Clear();
        }
    }
}
