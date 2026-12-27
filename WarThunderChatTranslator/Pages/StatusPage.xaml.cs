using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.FloatWindow;
using WarThunderChatTranslator.Helpers;

namespace WarThunderChatTranslator.Pages;

public sealed partial class StatusPage : Page
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool refreshing;

    public StatusPage()
    {
        InitializeComponent();
        timer.Tick += Refresh;
        Overlay.Toggled += (_, _) => FloatWindowController.Instance?.SetEnabled(Overlay.IsOn);
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        var controller = FloatWindowController.Instance;
        Overlay.IsEnabled = controller != null;
        if (controller != null)
        {
            SyncOverlay(controller.Enabled);
            controller.EnabledChanged += SyncOverlay;
        }
        var api = ApplicationConfig.GetSettings("TranslateAPI");
        var model = api == "CustomAI" ? ApplicationConfig.GetSettings("CustomAI_Model") : api;
        Service.Description = $"{model}  ·  目标语言 {ApplicationConfig.GetSettings("TargetLanguage")}";
        Probe.IsEnabled = TranslationHelper.Configured;
        if (!Probe.IsEnabled) Feedback.Text = "请先到翻译接口填写 API 地址和模型。";
        timer.Start();
        Refresh(null, null);
    }

    private void SyncOverlay(bool enabled) => Overlay.IsOn = enabled;

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        timer.Stop();
        if (FloatWindowController.Instance is { } controller)
            controller.EnabledChanged -= SyncOverlay;
    }

    private void ShowLatest()
    {
        var last = TranslationHelper.Latest;
        LastRequest.Text = last == null ? "暂无请求" : $"{last.State}  ·  {last.Milliseconds} ms  ·  {last.Time:HH:mm:ss}";
    }

    private async void Refresh(object sender, object args)
    {
        if (refreshing || MainWindow.Instance?.AppWindow.IsVisible == false) return;
        refreshing = true;
        try
        {
            ShowLatest();
            GameState.Text = (await ChatService.ProbeMatchStateAsync()) switch
            {
                true => "已连接 · 对局中",
                false => "已连接 · 未在对局中",
                null => "未连接"
            };
        }
        finally { refreshing = false; }
    }

    private async void Probe_Click(object sender, RoutedEventArgs e)
    {
        Probe.IsEnabled = false;
        Feedback.Text = "正在翻译测试消息…";
        try
        {
            const string sample = "Cover me at B2!";
            var result = await TranslationHelper.TranslateAsync(sample);
            Feedback.Text = $"{sample}  →  {result.Translation}";
        }
        catch { Feedback.Text = "测试失败，请检查接口地址、模型和网络设置。"; }
        finally
        {
            ShowLatest();
            Probe.IsEnabled = true;
        }
    }
}
