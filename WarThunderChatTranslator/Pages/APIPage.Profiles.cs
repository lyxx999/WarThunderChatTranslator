using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using WarThunderChatTranslator.Dialogs;
using WarThunderChatTranslator.Helpers;
using Profile = WarThunderChatTranslator.Helpers.ModelProfile;

namespace WarThunderChatTranslator.Pages;

public sealed partial class APIPage
{
    private void RenderModels()
    {
        var models = Profile.Load();
        ModelRows.Children.Clear();
        int active = 0;
        foreach (var model in models)
        {
            var index = models.IndexOf(model);
            var rank = !model.Enabled ? "已关闭" : ++active == 1 ? "首选" : $"备用 {active - 1}";
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var toggle = new ToggleSwitch
            {
                IsOn = model.Enabled, OnContent = "", OffContent = "", MinWidth = 48,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(toggle, "启用 " + model.Model);
            toggle.Toggled += (_, _) => ChangeModel(() => (model with { Enabled = toggle.IsOn }).Save());
            actions.Children.Add(toggle);

            void MoveButton(string glyph, string label, int offset)
            {
                var button = new Button
                {
                    Content = new FontIcon { Glyph = glyph, FontSize = 14 },
                    IsEnabled = index + offset >= 0 && index + offset < models.Count,
                    Padding = new Thickness(9, 8, 9, 8)
                };
                AutomationProperties.SetName(button, label + " " + model.Model);
                ToolTipService.SetToolTip(button, label);
                button.Click += (_, _) => ChangeModel(() =>
                {
                    models.RemoveAt(index);
                    models.Insert(index + offset, model);
                    Profile.SaveOrder(models);
                });
                actions.Children.Add(button);
            }
            MoveButton("\uE74A", "上移", -1);
            MoveButton("\uE74B", "下移", 1);
            var edit = new Button { Content = "编辑" };
            edit.Click += async (_, _) => await EditModel(model);
            actions.Children.Add(edit);
            var remove = new Button { Content = "删除" };
            AutomationProperties.SetName(remove, "删除 " + model.Model);
            remove.Click += async (_, _) =>
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = "删除模型？", Content = model.Label,
                    PrimaryButtonText = "删除", CloseButtonText = "取消"
                };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                    ChangeModel(() =>
                    {
                        Profile.SaveOrder(models.Where(p => p.Id != model.Id));
                        model.Delete();
                    });
            };
            actions.Children.Add(remove);
            ModelRows.Children.Add(new WinUICommunity.SettingsCard
            {
                Header = $"{rank}  ·  {model.Model}",
                Description = model.IsBuiltIn ? "内置翻译服务" : model.BaseUrl + model.Endpoint,
                Content = actions
            });
        }
        ProfileStatus.Text = active switch
        {
            0 when models.Count == 0 => "点击「添加模型」，选择自定义 AI、微软、Yandex 或 Google 翻译。",
            0 => "所有模型已关闭，浮窗只显示原文。",
            1 => "已开启 1 个模型。再开启一个即可自动降级。",
            _ => $"已开启 {active} 个模型。单个模型超时 5 秒，失败后跳过 30 秒。"
        };
    }

    private void ChangeModel(Action change)
    {
        try
        {
            change();
            TranslationHelper.UpdateTranslator();
            RenderModels();
        }
        catch (Exception ex)
        {
            RenderModels();
            ProfileStatus.Text = "保存失败 · " + ex.Message;
        }
    }

    private async void AddModel_Click(object sender, RoutedEventArgs e) => await EditModel();

    private async System.Threading.Tasks.Task EditModel(Profile existing = null)
    {
        var dialog = new ModelDialog(existing) { XamlRoot = XamlRoot, Commit = SaveModel };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) RenderModels();
    }

    private void SaveModel(Profile profile, string key)
    {
        var models = Profile.Load();
        if (models.Any(p => p.Id != profile.Id && (profile.IsBuiltIn
            ? p.Provider == profile.Provider
            : !p.IsBuiltIn && p.BaseUrl == profile.BaseUrl && p.Model == profile.Model
                && Profile.NormalizePath(p.Endpoint) == profile.Endpoint && p.Key == key)))
            throw new FormatException("该配置已在列表中，可直接编辑或开启。");
        profile.Save(key);
        if (!models.Any(p => p.Id == profile.Id)) Profile.SaveOrder(models.Append(profile));
        TranslationHelper.UpdateTranslator();
    }
}
