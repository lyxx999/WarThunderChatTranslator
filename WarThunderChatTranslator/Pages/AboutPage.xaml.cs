using Microsoft.UI.Xaml.Controls;
using WarThunderChatTranslator.Helpers;
using Windows.ApplicationModel.DataTransfer;

namespace WarThunderChatTranslator.Pages
{
    public sealed partial class AboutPage : Page
    {
        public string Version { get; } = $"版本：{UpdateHelper.CurrentVersion}";

        public string Repository => UpdateHelper.Repository;
        public System.Uri ReleasesUri => UpdateHelper.ReleasesUri;

        public AboutPage()
        {
            InitializeComponent();
        }

        private void HyperlinkButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            var dataPackage = new DataPackage
            {
                RequestedOperation = DataPackageOperation.Copy
            };
            dataPackage.SetText(UpdateHelper.ProjectUrl);
            Clipboard.SetContent(dataPackage);
            CopyTip.IsOpen = true;
        }

        private void SettingsCard_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            _ = Windows.System.Launcher.LaunchUriAsync(new System.Uri(UpdateHelper.ProjectUrl));
        }
    }
}
