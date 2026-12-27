using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Helpers;
using GTranslate;
using GTranslate.Translators;
using NLog;

namespace WarThunderChatTranslator.Pages
{
    public sealed partial class APIPage : Page
    {
        private readonly Logger _logger;
        private bool _loaded;

        public APIPage()
        {
            InitializeComponent();
            AdaptiveEditor.Configure(CustomAI_SystemPrompt);
            _logger = LogManager.GetCurrentClassLogger();
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            _loaded = false;
            var selectedAPI = ApplicationConfig.GetSettings("TranslateAPI") ?? "Microsoft";
            InitializeAPIPanel(selectedAPI);
            LoadLanguages();
            UpdateLanguageSupport(selectedAPI);
            CustomAI_SystemPrompt.Text = ApplicationConfig.GetSettings("CustomAI_SystemPrompt") ?? "";
            RenderModels();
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

        private void Bing_Token_TextChanged(object sender, RoutedEventArgs e)
        {
            if (_loaded)
            {
                ApplicationConfig.SaveSettings("Bing_Token", ((PasswordBox)sender).Password);
            }
        }

        private void CustomAI_SystemPrompt_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            ApplicationConfig.SaveSettings("CustomAI_SystemPrompt", ((TextBox)sender).Text);
            if (ApplicationConfig.GetSettings("TranslateAPI") == "CustomAI") TranslationHelper.UpdateTranslator();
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