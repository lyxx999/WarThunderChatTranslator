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
    public sealed partial class TestPage : Page
    {
        public TestPage()
        {
            InitializeComponent();
            LoadTestSuites();
            Unloaded += (_, _) => _stopTests = true;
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
            if (!TranslationHelper.Configured)
            {
                TestStatus.Text = "请先到翻译接口填写 API 地址和模型。";
                return;
            }

            var cases = (TestCase[])((ComboBoxItem)TestSuite.SelectedItem).Tag;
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

                RunTests.IsEnabled = TestSuite.IsEnabled = true;
            }
        }

    }
}
