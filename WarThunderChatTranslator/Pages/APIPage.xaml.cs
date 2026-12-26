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
    public sealed partial class APIPage : Page
    {
        private readonly Logger _logger;
        private bool _loaded;

        public APIPage()
        {
            InitializeComponent();
            AdaptiveEditor.Configure(CustomAI_SystemPrompt, CustomAI_BaseUrl, CustomAI_ApiKey, CustomAI_Model, CustomAI_Endpoint, Bing_Token);
            _logger = LogManager.GetCurrentClassLogger();
            LoadTestSuites();
            Unloaded += (_, _) => _stopTests = true;
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            var selectedAPI = ApplicationConfig.GetSettings("TranslateAPI") ?? "Microsoft";
            InitializeAPIPanel(selectedAPI);
            LoadLanguages();
            UpdateLanguageSupport(selectedAPI);
            LoadCustomAIFields();
            DictionaryEnabled.IsOn = ApplicationConfig.GetSettings("OfflineDictionary") != "off";
            ShowDictionaryStatus();
            _loaded = true;
        }

        private void InitializeAPIPanel(String selectedAPI)
        {
            APIPanel.SelectedIndex = selectedAPI switch
            {
                "Yandex" => 1,
                "Bing" => 2,
                "Google" => 3,
                "CustomAI" => 4,
                _ => 0
            };
        }

        private void LoadCustomAIFields()
        {
            CustomAI_BaseUrl.Text = ApplicationConfig.GetSettings("CustomAI_BaseUrl") ?? "";
            CustomAI_ApiKey.Text = ApplicationConfig.GetSettings("CustomAI_ApiKey") ?? "";
            CustomAI_Model.Text = ApplicationConfig.GetSettings("CustomAI_Model") ?? "";
            CustomAI_Endpoint.Text = ApplicationConfig.GetSettings("CustomAI_Endpoint") ?? "/chat/completions";
            CustomAI_SystemPrompt.Text = ApplicationConfig.GetSettings("CustomAI_SystemPrompt") ?? "";
        }

        private bool CustomAIConfigValid(out string missing)
        {
            missing = "";
            if (string.IsNullOrWhiteSpace(CustomAI_BaseUrl.Text))
            {
                missing = "API地址";
                return false;
            }
            if (string.IsNullOrWhiteSpace(CustomAI_Model.Text))
            {
                missing = "模型";
                return false;
            }
            return true;
        }

        private void SaveAndRebuildCustomAI()
        {
            if (!_loaded || ApplicationConfig.GetSettings("TranslateAPI") != "CustomAI") return;
            try
            {
                TranslationHelper.UpdateTranslator();
            }
            catch (Exception ex)
            {
                _logger.Debug($"自定义AI配置未生效，保留上一可用翻译器：{ex.Message}");
            }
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
            SaveAndRebuildCustomAI();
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

        private void LoadLanguages()
        {
            var languageDictionary = GTranslate.Language.LanguageDictionary;
            var savedLanguage = ApplicationConfig.GetSettings("TargetLanguage");

            foreach (var language in languageDictionary.Values)
            {
                var comboBoxItem = new ComboBoxItem
                {
                    Content = language.NativeName,
                    Tag = language,
                    IsSelected = language.ISO6391 == savedLanguage
                };
                TargetLanguage.Items.Add(comboBoxItem);
            }
        }

        private void APIPanel_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loaded) return;

            var selectedTag = ((ComboBoxItem)APIPanel.SelectedItem)?.Tag?.ToString();
            if (string.IsNullOrEmpty(selectedTag)) return;

            ApplicationConfig.SaveSettings("TranslateAPI", selectedTag);
            if (selectedTag == "CustomAI" && !CustomAIConfigValid(out string missing))
            {
                ShowToastNotification("自定义AI尚未配置完成", $"请填写{missing}后，再点击一次该选项或测试翻译功能");
                return;
            }
            TranslationHelper.UpdateTranslator();
            UpdateLanguageSupport(selectedTag);
        }

        private void UpdateLanguageSupport(string selectedTag)
        {
            foreach (ComboBoxItem item in TargetLanguage.Items)
            {
                if (item.Tag is Language language)
                {
                    item.IsEnabled = selectedTag switch
                    {
                        "Microsoft" => language.IsServiceSupported(TranslationServices.Microsoft),
                        "Yandex" => language.IsServiceSupported(TranslationServices.Yandex),
                        "Bing" => language.IsServiceSupported(TranslationServices.Bing),
                        "Google" => language.IsServiceSupported(TranslationServices.Google),
                        _ => true,
                    };
                }
            }
        }

        private sealed record TestCase(string Source, string Criteria);
        private bool _testing;
        private bool _stopTests;

        private void LoadTestSuites()
        {
            using var stream = typeof(APIPage).Assembly.GetManifestResourceStream("TranslationTests.json");
            using var reader = new StreamReader(stream);
            var suites = JsonConvert.DeserializeObject<Dictionary<string, TestCase[]>>(reader.ReadToEnd());
            suites.Add("全部去重", suites.Values.SelectMany(group => group).DistinctBy(item => item.Source).ToArray());
            foreach (var (name, cases) in suites)
            {
                TestSuite.Items.Add(new ComboBoxItem { Content = $"{name} · {cases.Length} 条", Tag = cases });
            }
            TestSuite.SelectedIndex = 0;
        }

        private async void RunTests_Click(object sender, RoutedEventArgs e)
        {
            if (_testing)
            {
                _stopTests = true;
                RunTests.IsEnabled = false;
                TestStatus.Text = "当前请求结束后停止…";
                return;
            }

            TestStatus.Visibility = Visibility.Visible;
            TestRows.Children.Clear();
            TestScroll.Visibility = Visibility.Collapsed;
            if (ApplicationConfig.GetSettings("TranslateAPI") == "CustomAI" && !CustomAIConfigValid(out var missing))
            {
                TestStatus.Text = $"请先填写{missing}";
                return;
            }

            var cases = (TestCase[])((ComboBoxItem)TestSuite.SelectedItem).Tag;
            _testing = true;
            _stopTests = false;
            foreach (var control in ApiSettings.Children.OfType<Control>()) control.IsEnabled = false;
            TestSuite.IsEnabled = false;
            RunTests.Content = "停止测试";
            try
            {
                TranslationHelper.UpdateTranslator();
                TestScroll.Visibility = Visibility.Visible;
                int done = 0, failed = 0, fallback = 0;
                double totalMs = 0;
                foreach (var item in cases)
                {
                    if (_stopTests) break;
                    TestStatus.Text = $"正在测试 {done + 1}/{cases.Length} · {item.Source}";
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    string output;
                    try
                    {
                        var result = await TranslationHelper.TranslateAsync(item.Source);
                        timer.Stop();
                        if (result.Service == "原文回退") fallback++;
                        output = $"{result.Translation}（{result.Service}）";
                    }
                    catch (Exception ex)
                    {
                        timer.Stop();
                        failed++;
                        output = $"请求失败 · {ex.GetBaseException().Message}";
                    }

                    done++;
                    totalMs += timer.Elapsed.TotalMilliseconds;
                    TestRows.Children.Add(new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                        Margin = new Thickness(0, 4, 12, 8),
                        Text = $"{done:00}   {item.Source}   ·   {timer.Elapsed.TotalMilliseconds:F0} ms\n译文　{output}\n要点　{item.Criteria}"
                    });
                }

                var state = done == cases.Length ? "已完成" : "已停止";
                TestStatus.Text = $"{state} {done}/{cases.Length} · 失败 {failed} · 原文回退 {fallback} · 平均耗时 {totalMs / Math.Max(1, done):F0} ms（含失败请求）";
            }
            catch (Exception ex)
            {
                TestStatus.Text = $"测试中断 · {ex.GetBaseException().Message}";
            }
            finally
            {
                _testing = false;
                RunTests.Content = "开始测试";
                foreach (var control in ApiSettings.Children.OfType<Control>()) control.IsEnabled = true;
                RunTests.IsEnabled = TestSuite.IsEnabled = true;
            }
        }

        private void ShowToastNotification(string title, string message, string subtitle = "")
        {
            var toastXml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText04);
            var stringElements = toastXml.GetElementsByTagName("text");

            stringElements[0].AppendChild(toastXml.CreateTextNode(title));
            stringElements[1].AppendChild(toastXml.CreateTextNode(message));
            if (!string.IsNullOrEmpty(subtitle))
            {
                stringElements[2].AppendChild(toastXml.CreateTextNode(subtitle));
            }

            var toast = new ToastNotification(toastXml);
            ToastNotificationManager.CreateToastNotifier().Show(toast);
        }

        private void Bing_Token_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loaded)
            {
                ApplicationConfig.SaveSettings("Bing_Token", ((TextBox)sender).Text);
            }
        }

        private void CustomAI_BaseUrl_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("CustomAI_BaseUrl", ((TextBox)sender).Text);
            SaveAndRebuildCustomAI();
        }

        private void CustomAI_ApiKey_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("CustomAI_ApiKey", ((TextBox)sender).Text);
            SaveAndRebuildCustomAI();
        }

        private void CustomAI_Model_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("CustomAI_Model", ((TextBox)sender).Text);
            SaveAndRebuildCustomAI();
        }

        private void CustomAI_Endpoint_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("CustomAI_Endpoint", ((TextBox)sender).Text);
            SaveAndRebuildCustomAI();
        }

        private void CustomAI_SystemPrompt_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("CustomAI_SystemPrompt", ((TextBox)sender).Text);
            SaveAndRebuildCustomAI();
        }

        private void TargetLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loaded && TargetLanguage.SelectedItem is ComboBoxItem selectedItem && selectedItem.Tag is Language selectedLanguage)
            {
                ApplicationConfig.SaveSettings("TargetLanguage", selectedLanguage.ISO6391);
                _logger.Debug($"设置目标语言为{selectedLanguage.ISO6391}");
            }
        }
    }
}