using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Newtonsoft.Json;
using WarThunderChatTranslator.Dialogs;
using WarThunderChatTranslator.Helpers;
using Windows.Storage;
using Windows.Storage.Pickers;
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
            var menu = new MenuFlyout();
            var export = new MenuFlyoutItem { Text = "导出配置" };
            export.Click += (_, _) => ExportProfile(model);
            var remove = new MenuFlyoutItem { Text = "删除模型" };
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
            menu.Items.Add(export);
            menu.Items.Add(remove);
            var more = new Button { Content = new FontIcon { Glyph = "\uE712", FontSize = 15 }, Flyout = menu };
            AutomationProperties.SetName(more, model.Model + " 更多操作");
            ToolTipService.SetToolTip(more, "导出或删除");
            actions.Children.Add(more);
            ModelRows.Children.Add(new WinUICommunity.SettingsCard
            {
                Header = $"{rank}  ·  {model.Model}",
                Description = model.BaseUrl + model.Endpoint,
                Content = actions
            });
        }
        ProfileStatus.Text = active switch
        {
            0 when models.Count == 0 => "还没有模型。点击「添加模型」配置第一个翻译接口。",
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

    private async System.Threading.Tasks.Task EditModel(Profile existing = null, Profile imported = null)
    {
        var dialog = new ModelDialog(existing, imported) { XamlRoot = XamlRoot, Commit = SaveModel };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) RenderModels();
    }

    private void SaveModel(Profile profile, string key)
    {
        var models = Profile.Load();
        if (models.Any(p => p.Id != profile.Id && p.BaseUrl == profile.BaseUrl && p.Model == profile.Model
            && Profile.NormalizePath(p.Endpoint) == profile.Endpoint && p.Key == key))
            throw new FormatException("该配置已在列表中，可直接编辑或开启。");
        profile.Save(key);
        if (!models.Any(p => p.Id == profile.Id)) Profile.SaveOrder(models.Append(profile));
        TranslationHelper.UpdateTranslator();
    }

    private async void ExportProfile(Profile p)
    {
        try
        {
            var key = p.Key;
            if (!string.IsNullOrEmpty(key) && (p.BaseUrl.Contains(key) || p.Model.Contains(key) || p.Endpoint.Contains(key)))
                throw new FormatException("请从地址、模型名和路径中移除密钥后再导出。");
            var picker = new FileSavePicker { SuggestedFileName = "WT-Model" };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).SettingsHandle);
            picker.FileTypeChoices.Add("JSON", new[] { ".json" });
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var data = new { p.BaseUrl, p.Model, p.Endpoint };
            await FileIO.WriteTextAsync(file, JsonConvert.SerializeObject(data, Formatting.Indented));
            ProfileStatus.Text = "已导出该模型，不含密钥和提示词。";
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; }
    }

    private async void ImportProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).SettingsHandle);
            picker.FileTypeFilter.Add(".json");
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;
            if ((await file.GetBasicPropertiesAsync()).Size > 16384) throw new FormatException("配置文件过大。");
            var data = JsonConvert.DeserializeObject<Profile>(await FileIO.ReadTextAsync(file));
            if (data == null) throw new FormatException("模型配置为空。");
            await EditModel(imported: data);
        }
        catch (JsonException) { ProfileStatus.Text = "无法识别模型配置文件。"; }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; }
    }
}
