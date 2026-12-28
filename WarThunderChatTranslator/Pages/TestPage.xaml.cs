using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Newtonsoft.Json;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Helpers;

namespace WarThunderChatTranslator.Pages;

public sealed partial class TestPage : Page
{
    private readonly List<ModelProfile> profiles;
    private readonly Dictionary<string, Grid> summaryRows = new();
    private TranslationTestRun run;
    private StackPanel sampleCard;
    private string model, suite, language, mode;
    private DateTime started;
    private bool testing, stopTests, compact;
    private TestMode Mode => (TestMode)ModePicker.SelectedIndex;
    private TestCase[] Cases => (TestCase[])((ComboBoxItem)TestSuite.SelectedItem).Tag;
    private ModelProfile Selected => ModelPicker.SelectedIndex < 0 ? null : profiles[ModelPicker.SelectedIndex];

    public TestPage()
    {
        InitializeComponent();
        profiles = ModelProfile.Load();
        for (int i = 0; i < profiles.Count; i++)
            ModelPicker.Items.Add(TranslationTestRun.Label(profiles[i], i));
        if (profiles.Count > 0) ModelPicker.SelectedIndex = 0;
        LoadTestSuites();
        ModePicker.SelectedIndex = 0;
        ModePicker.SelectionChanged += (_, _) => UpdatePlan();
        TestSuite.SelectionChanged += (_, _) => UpdatePlan();
        ModelPicker.SelectionChanged += (_, _) => UpdatePlan();
        Unloaded += (_, _) => stopTests = true;
        UpdatePlan();
    }

    private void LoadTestSuites()
    {
        using var stream = typeof(TestPage).Assembly.GetManifestResourceStream("TranslationTests.json");
        using var reader = new StreamReader(stream);
        var suites = JsonConvert.DeserializeObject<Dictionary<string, TestCase[]>>(reader.ReadToEnd());
        suites.Add("全部去重", suites.Values.SelectMany(group => group).GroupBy(item => item.Source)
            .Select(g => new TestCase(g.Key, string.Join(" / ", g.Select(c => c.Criteria).Distinct()))).ToArray());
        foreach (var (name, cases) in suites)
            TestSuite.Items.Add(new ComboBoxItem { Content = $"{name} · {cases.Length} 条", Tag = cases });
        TestSuite.SelectedIndex = 0;
    }

    private void UpdatePlan()
    {
        ModelPicker.Visibility = Mode == TestMode.Single ? Visibility.Visible : Visibility.Collapsed;
        bool ready = Mode switch
        {
            TestMode.Overall => TranslationHelper.Configured,
            TestMode.Single => Selected != null,
            _ => profiles.Count > 0
        };
        RunTests.IsEnabled = ready;
        if (!ready)
        {
            PlanHint.Text = Mode == TestMode.Overall ? "请先配置整体服务或开启模型。也可以单独测试已关闭的模型。"
                : "请先到「翻译接口」的「自定义 AI / 多服务降级」中添加模型。";
            return;
        }

        int disabled = profiles.Count(p => !p.Enabled);
        bool usesList = ApplicationConfig.GetSettings("TranslateAPI") == "CustomAI";
        PlanHint.Text = Mode switch
        {
            TestMode.Overall when usesList && profiles.Count - disabled > 1 =>
                $"从首选服务开始，失败时按顺序切换。已开启 {profiles.Count - disabled} 个服务，测试不影响游戏中的降级冷却。",
            TestMode.Overall => $"使用当前翻译服务 {TranslationHelper.ModelLabel}。",
            TestMode.Single => "仅调用选中的模型，失败不降级。" + (Selected?.Enabled == false
                ? "该模型已关闭，测试会实际调用它，不会更改开关。" : ""),
            _ => $"{profiles.Count} 个模型 × {Cases.Length} 条语料，共 {profiles.Count * Cases.Length} 次测试。" +
                (disabled > 0 ? $"包括 {disabled} 个已关闭的模型。" : "") + "逐条串行调用，不降级，可能产生费用。"
        };
    }

    private async void RunTests_Click(object sender, RoutedEventArgs e)
    {
        if (testing)
        {
            stopTests = true;
            RunTests.IsEnabled = false;
            TestStatus.Text = "当前请求结束后停止…";
            return;
        }
        await StartTestsAsync();
    }

    private async Task StartTestsAsync()
    {
        run = new TranslationTestRun(Cases, Mode, profiles, Selected?.Id);
        if (run.Total == 0) return;
        testing = true;
        stopTests = false;
        model = Mode switch
        {
            TestMode.Overall => TranslationHelper.ModelLabel,
            TestMode.Single => ModelPicker.SelectedItem.ToString(),
            _ => $"全部 {profiles.Count} 个模型"
        };
        mode = ModePicker.SelectedItem.ToString();
        suite = ((ComboBoxItem)TestSuite.SelectedItem).Content.ToString();
        language = ApplicationConfig.GetSettings("TargetLanguage");
        started = DateTime.Now;
        Export.IsEnabled = TestSuite.IsEnabled = ModePicker.IsEnabled = ModelPicker.IsEnabled = false;
        RunTests.Content = "停止测试";
        Summary.Children.Clear();
        summaryRows.Clear();
        TestRows.Children.Clear();
        Progress.Maximum = run.Total;
        Progress.Value = 0;
        Progress.Visibility = TestScroll.Visibility = Visibility.Visible;
        TestScroll.ChangeView(null, 0, null);
        try
        {
            await run.RunAsync(
                p => TranslationHelper.CreateTestService(p, language, () => !stopTests),
                () => stopTests,
                (sample, name) => TestStatus.Text = $"正在测试 {run.Rows.Count + 1}/{run.Total}   ·   {name}   ·   第 {sample + 1} 条",
                row =>
                {
                    Progress.Value = run.Rows.Count;
                    AddRow(row);
                    UpdateSummary();
                });
            string state = run.Rows.Count == run.Total ? "已完成" : "已停止";
            TestStatus.Text = $"{mode}   ·   {suite}   ·   {language}   ·   {state} {run.Rows.Count}/{run.Total}";
        }
        catch (Exception ex)
        {
            TestStatus.Text = $"测试中断 · {ex.GetBaseException().GetType().Name}";
        }
        finally
        {
            Export.IsEnabled = run.Rows.Count > 0;
            testing = false;
            Progress.Visibility = Visibility.Collapsed;
            RunTests.Content = "开始测试";
            TestSuite.IsEnabled = ModePicker.IsEnabled = ModelPicker.IsEnabled = true;
            UpdatePlan();
        }
    }

    private void Results_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        SetCompact(e.NewSize.Width < 660);
    }

    private void SetCompact(bool narrow)
    {
        if (compact == narrow) return;
        compact = narrow;
        Grid.SetRow(RunTests, narrow ? 1 : 0);
        Grid.SetColumn(RunTests, narrow ? 0 : 2);
        Grid.SetColumnSpan(RunTests, narrow ? 2 : 1);
        RunTests.Margin = narrow ? new Thickness(0, 10, 0, 0) : new Thickness(0);
        if (run?.Rows.Count > 0)
        {
            Summary.Children.Clear();
            summaryRows.Clear();
            TestRows.Children.Clear();
            UpdateSummary();
            foreach (var row in run.Rows) AddRow(row);
        }
    }

    private static TextBlock Text(string value, bool strong = false, bool muted = false) => new()
    {
        Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        Opacity = muted ? .75 : 1
    };

    private Grid Pair(string left, string right, bool stack = false)
    {
        var line = new Grid { ColumnSpacing = 12, RowSpacing = 2 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var detail = Text(right, muted: true);
        if (stack)
        {
            line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(detail, 1);
        }
        else
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(detail, 1);
        }
        line.Children.Add(Text(left, strong: true));
        line.Children.Add(detail);
        return line;
    }

    private void UpdateSummary()
    {
        foreach (var s in run.Summaries())
        {
            string elapsed = s.AverageSuccessMs is double ms ? $"{ms:F0} ms" : "—";
            string detail = $"成功 {s.Success}    失败 {s.Failed}    原文回退 {s.Passthrough}    成功平均耗时 {elapsed}";
            if (!summaryRows.TryGetValue(s.Model, out var line))
            {
                line = Pair(s.Model == TranslationTestRun.Overall ? model : s.Model, detail, compact);
                summaryRows.Add(s.Model, line);
                Summary.Children.Add(line);
            }
            else
            {
                var text = (TextBlock)line.Children[1];
                if (text.Text != detail) text.Text = detail;
            }
        }
    }

    private void AddRow(TestResult row)
    {
        if (row.Sample > TestRows.Children.Count)
        {
            sampleCard = new StackPanel { Spacing = 6, Padding = new Thickness(14, 12, 14, 12),
                CornerRadius = new CornerRadius(8),
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] };
            sampleCard.Children.Add(Text($"{row.Sample}.  {row.Source}", strong: true));
            sampleCard.Children.Add(Text($"参考要点　{row.Criteria}", muted: true));
            TestRows.Children.Add(sampleCard);
        }

        var response = new StackPanel { Spacing = 3, Margin = new Thickness(0, 4, 0, 0) };
        var name = row.Model == TranslationTestRun.Overall ? row.Service ?? row.Model : row.Model;
        var heading = Pair(name, $"{row.State}    {row.ElapsedMs} ms");
        if (row.State != TranslationTestRun.Success)
        {
            var detail = (TextBlock)heading.Children[1];
            detail.Opacity = 1;
            detail.FontWeight = FontWeights.SemiBold;
        }
        response.Children.Add(heading);
        if (row.State != TranslationTestRun.Failed || row.Translation != row.State) response.Children.Add(Text(row.Translation));
        sampleCard.Children.Add(response);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (run == null || testing) return;
        var json = JsonConvert.SerializeObject(new { started, mode, model, language, suite,
            planned = run.Total, summary = run.Summaries(), rows = run.Rows }, Formatting.Indented);
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"WT-Translation-{started:yyyyMMdd-HHmmss}" };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).SettingsHandle);
            picker.FileTypeChoices.Add("JSON", new[] { ".json" });
            var file = await picker.PickSaveFileAsync();
            if (file != null) await Windows.Storage.FileIO.WriteTextAsync(file, json);
        }
        catch (Exception ex) { TestStatus.Text = $"导出失败 · {ex.GetBaseException().GetType().Name}"; }
    }
}
