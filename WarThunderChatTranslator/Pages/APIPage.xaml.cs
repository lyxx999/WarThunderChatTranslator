using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
            AdaptiveEditor.Configure(CustomAI_SystemPrompt, CustomAI_BaseUrl, CustomAI_Model, CustomAI_Endpoint);
            _logger = LogManager.GetCurrentClassLogger();
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            _loaded = false;
            var selectedAPI = ApplicationConfig.GetSettings("TranslateAPI") ?? "Microsoft";
            InitializeAPIPanel(selectedAPI);
            LoadLanguages();
            UpdateLanguageSupport(selectedAPI);
            LoadCustomAIFields();
            LoadProfiles();
            Bing_Token.Password = ApplicationConfig.GetSettings("Bing_Token") ?? "";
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
            CustomAI_ApiKey.Password = ApplicationConfig.GetSettings("CustomAI_ApiKey") ?? "";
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

        private void SaveAndRebuildCustomAI(bool promptChanged = false)
        {
            if (!_loaded || ApplicationConfig.GetSettings("TranslateAPI") != "CustomAI") return;
            if (ModelProfile.Enabled && !promptChanged) return;
            ProfileStatus.Text = CustomAIConfigValid(out _) ? "当前设置已自动保存" : "请填写 API 地址和模型名称";
            try
            {
                TranslationHelper.UpdateTranslator();
            }
            catch (Exception ex)
            {
                _logger.Debug($"自定义AI配置未生效，保留上一可用翻译器：{ex.Message}");
            }
        }

        private void LoadLanguages()
        {
            TargetLanguage.Items.Clear();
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
            if (selectedTag == "CustomAI" && !ModelProfile.Enabled && !CustomAIConfigValid(out string missing))
            {
                TranslationHelper.UpdateTranslator();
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

        private void Bing_Token_TextChanged(object sender, RoutedEventArgs e)
        {
            if (_loaded)
            {
                ApplicationConfig.SaveSettings("Bing_Token", ((PasswordBox)sender).Password);
            }
        }

        private void CustomAI_BaseUrl_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            if (CustomAI_BaseUrl.Text == ApplicationConfig.GetSettings("CustomAI_BaseUrl")) return;
            // Never reuse the old provider's key while typing another server address.
            if (CustomAI_ApiKey.Password.Length > 0)
            {
                CustomAI_ApiKey.Password = "";
                ApplicationConfig.SaveSettings("CustomAI_ApiKey", "");
            }
            ApplicationConfig.SaveSettings("CustomAI_BaseUrl", ((TextBox)sender).Text);
            SaveAndRebuildCustomAI();
        }

        private void CustomAI_ApiKey_TextChanged(object sender, RoutedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("CustomAI_ApiKey", ((PasswordBox)sender).Password);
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
            SaveAndRebuildCustomAI(promptChanged: true);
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