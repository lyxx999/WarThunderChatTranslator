using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Helpers;
using GTranslate;
using GTranslate.Translators;
using NLog;
using Windows.UI.Notifications;

namespace WarThunderChatTranslator.Pages
{
    public sealed partial class DictionaryPage : Page
    {
        public DictionaryPage()
        {
            InitializeComponent();
        }

        private bool _loaded;
        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            DictionaryEnabled.IsOn = ApplicationConfig.GetSettings("OfflineDictionary") != "off";
            ShowDictionaryStatus();
            _loaded = true;
        }

        private void ShowDictionaryStatus()
        {
            var lex = TranslationHelper.Dictionary;
            DictionaryStatus.Text = $"已加载 {lex.Count} 个别名。" + (lex.Error ??
                "自定义词条优先。编辑目录内的 JSON 后点击重新加载。");
        }

        private void Dictionary_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("OfflineDictionary", DictionaryEnabled.IsOn ? "on" : "off");
            if (ApplicationConfig.GetSettings("TranslateAPI") == "CustomAI")
            {
                try { TranslationHelper.UpdateTranslator(); }
                catch { DictionaryStatus.Text = "已保存，请到翻译接口检查 AI 配置。"; return; }
            }
            ShowDictionaryStatus();
        }

        private void ReloadDictionary_Click(object sender, RoutedEventArgs e)
        {
            var lex = TranslationHelper.Dictionary;
            if (lex.Reload()) ShowDictionaryStatus();
            else DictionaryStatus.Text = lex.Error + "。保留上次加载的词库。";
        }

        private async void OpenDictionary_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folder = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFolderAsync(
                    "Dictionaries", Windows.Storage.CreationCollisionOption.OpenIfExists);
                if (!await Windows.System.Launcher.LaunchFolderAsync(folder))
                    DictionaryStatus.Text = folder.Path;
            }
            catch (Exception ex) { DictionaryStatus.Text = "无法打开目录：" + ex.Message; }
        }

        private async void ImportDictionary_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            button.IsEnabled = false;
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).SettingsHandle);
                picker.FileTypeFilter.Add(".json");
                var picked = await picker.PickSingleFileAsync();
                if (picked == null) return;
                var lex = TranslationHelper.Dictionary;
                var folder = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFolderAsync(
                    "Dictionaries", Windows.Storage.CreationCollisionOption.OpenIfExists);
                if ((await picked.GetBasicPropertiesAsync()).Size > 2_000_000)
                {
                    DictionaryStatus.Text = "导入失败：文件超过 2 MB。";
                    return;
                }
                if (await folder.TryGetItemAsync(picked.Name) != null)
                {
                    DictionaryStatus.Text = "已存在同名文件。请在词库目录中编辑或替换后重新加载。";
                    return;
                }
                var copy = await picked.CopyAsync(folder, picked.Name, Windows.Storage.NameCollisionOption.FailIfExists);
                if (!lex.Reload())
                {
                    var error = lex.Error;
                    await copy.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
                    lex.Reload();
                    DictionaryStatus.Text = "未导入：" + error;
                    return;
                }
                ShowDictionaryStatus();
            }
            catch (Exception ex) { DictionaryStatus.Text = "导入失败：" + ex.Message; }
            finally { button.IsEnabled = true; }
        }

    }
}
