using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Helpers;

namespace WarThunderChatTranslator.Pages
{
    public sealed partial class TestPage : Page
    {
        public TestPage()
        {
            InitializeComponent();
            LoadTestSuites();
            Unloaded += (_, _) => _stopTests = true;
        }

        private sealed record TestCase(string Source, string Criteria);
        private sealed record Result(string Source, string Translation, string Criteria, long ElapsedMs, string State);
        private readonly List<Result> rows = new();
        private bool compact;
        private string model, suite, language;
        private DateTime started;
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

            Export.IsEnabled = false;
            rows.Clear();
            Headings.Children.Clear();
            Progress.Visibility = Visibility.Collapsed;
            TestRows.Children.Clear();
            TestScroll.Visibility = Visibility.Collapsed;
            if (!TranslationHelper.Configured)
            {
                TestStatus.Text = "请先到翻译接口填写 API 地址和模型。";
                return;
            }

            var cases = (TestCase[])((ComboBoxItem)TestSuite.SelectedItem).Tag;
            var provider = ApplicationConfig.GetSettings("TranslateAPI");
            model = provider == "CustomAI" ? ApplicationConfig.GetSettings("CustomAI_Model") : provider;
            suite = ((ComboBoxItem)TestSuite.SelectedItem).Content.ToString();
            language = ApplicationConfig.GetSettings("TargetLanguage");
            started = DateTime.Now;
            Progress.Maximum = cases.Length;
            Progress.Value = 0;
            Progress.Visibility = Visibility.Visible;
            _testing = true;
            _stopTests = false;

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
                    string output, outcome;
                    try
                    {
                        var result = await TranslationHelper.TranslateAsync(item.Source);
                        timer.Stop();
                        if (result.Service == "原文回退") fallback++;
                        outcome = result.Service;
                        output = result.Translation;
                    }
                    catch (Exception ex)
                    {
                        timer.Stop();
                        failed++;
                        outcome = "请求失败";
                        output = ex.GetBaseException().GetType().Name;
                    }

                    done++;
                    totalMs += timer.Elapsed.TotalMilliseconds;
                    Progress.Value = done;
                    var row = new Result(item.Source, output, item.Criteria, timer.ElapsedMilliseconds, outcome);
                    rows.Add(row);
                    if (done == 1) RenderResults();
                    else TestRows.Children.Add(BuildRow(row));
                }

                var state = done == cases.Length ? "已完成" : "已停止";
                TestStatus.Text = $"{model} · {state} {done}/{cases.Length} · 失败 {failed} · 原文回退 {fallback} · 平均耗时 {totalMs / Math.Max(1, done):F0} ms（含失败请求）";
            }
            catch (Exception ex)
            {
                TestStatus.Text = $"测试中断 · {ex.GetBaseException().Message}";
            }
            finally
            {
                Export.IsEnabled = rows.Count > 0;
                _testing = false;
                RunTests.Content = "开始测试";

                RunTests.IsEnabled = TestSuite.IsEnabled = true;
            }
        }

        private void Results_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var narrow = e.NewSize.Width < 680;
            if (compact == narrow) return;
            compact = narrow;
            if (rows.Count > 0) RenderResults();
        }

        private void RenderResults()
        {
            Headings.Children.Clear();
            TestRows.Children.Clear();
            if (!compact) Headings.Children.Add(BuildRow(null));
            foreach (var row in rows) TestRows.Children.Add(BuildRow(row));
        }

        private Grid BuildRow(Result row)
        {
            var grid = new Grid { ColumnSpacing = 12, RowSpacing = 5, Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(6) };
            if (row != null)
                grid.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"];
            var labels = new[] { "原文", "译文", "参考要点", "耗时" };
            var values = row == null ? labels : new[] { row.Source, row.Translation, row.Criteria, $"{row.ElapsedMs} ms" };
            if (row?.State is "请求失败" or "原文回退") values[1] = $"[{row.State}] {values[1]}";
            for (int i = 0; i < values.Length; i++)
            {
                var cell = new TextBlock
                {
                    Text = compact ? $"{labels[i]}　{values[i]}" : values[i],
                    TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = row != null,
                    FontWeight = row == null ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
                };
                if (compact)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetRow(cell, i);
                }
                else
                {
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 3 ? new GridLength(80) : new GridLength(1, GridUnitType.Star) });
                    Grid.SetColumn(cell, i);
                }
                grid.Children.Add(cell);
            }
            return grid;
        }

        private async void Export_Click(object sender, RoutedEventArgs e)
        {
            var json = JsonConvert.SerializeObject(new { started, model, language, suite, rows }, Formatting.Indented);
            try
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"WT-Translation-{started:yyyyMMdd-HHmmss}" };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).SettingsHandle);
                picker.FileTypeChoices.Add("JSON", new[] { ".json" });
                var file = await picker.PickSaveFileAsync();
                if (file != null) await Windows.Storage.FileIO.WriteTextAsync(file, json);
            }
            catch (Exception ex) { TestStatus.Text = $"导出失败 · {ex.Message}"; }
        }
    }
}
