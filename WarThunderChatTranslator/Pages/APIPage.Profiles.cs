using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Profile = WarThunderChatTranslator.Helpers.ModelProfile;
using Newtonsoft.Json;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Helpers;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace WarThunderChatTranslator.Pages;

public sealed partial class APIPage
{
    private const string IndexKey = "AI_ProfileIds";
    private readonly List<Profile> saved = new();

    private readonly List<string> priority = new();

    private void LoadProfiles()
    {
        saved.Clear();
        foreach (var id in (ApplicationConfig.GetSettings(IndexKey) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var profile = Profile.Read(id);
            if (profile != null) saved.Add(profile);
            else ProfileStatus.Text = "有配置损坏，已跳过。";
        }
        priority.Clear();
        priority.AddRange(Profile.Order.Where(id => saved.Any(p => p.Id == id)));
        FallbackEnabled.IsOn = Profile.Enabled;
        RefreshProfiles();
        RenderOrder();
    }

    private void RenderOrder()
    {
        FallbackRows.Children.Clear();
        var active = FallbackEnabled.IsOn;
        ApplyButton.Content = active ? "载入编辑" : "应用";
        FallbackEnabled.IsEnabled = active || priority.Count >= 2;
        OrderStatus.Text = active
            ? "顺序自动保存。下方为单模型编辑区，修改列表中的密钥后请点「保存当前」。全部失败时保留原文。"
            : $"已加入 {priority.Count} 个模型，至少加入两个才可开启。移出列表不会删除配置。";
        for (int i = 0; i < priority.Count; i++)
        {
            var index = i;
            var profile = saved.First(p => p.Id == priority[index]);
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock
            {
                Text = $"{index + 1}  {(index == 0 ? "首选" : "备用")}  ·  {profile.Model}",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
            };
            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            details.Children.Add(label);
            details.Children.Add(new TextBlock { Text = profile.BaseUrl + profile.Endpoint,
                FontSize = 12, Opacity = .75, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(details);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);
            void ActionButton(string text, int delta, bool enabled)
            {
                var button = new Button { Content = text, IsEnabled = enabled, Padding = new Thickness(8,5,8,5) };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text + " " + profile.Model);
                button.Click += (_, _) => ChangePriority(index, delta);
                actions.Children.Add(button);
            }
            ActionButton("上移", -1, i > 0);
            ActionButton("下移", 1, i + 1 < priority.Count);
            ActionButton("移出", 0, !active || priority.Count > 2);
            FallbackRows.Children.Add(row);
        }
        if (active && priority.Count <= 2) OrderStatus.Text += " 如要移出模型，请先关闭自动降级或加入更多模型。";
    }

    private void ChangePriority(int index, int delta)
    {
        var id = priority[index];
        priority.RemoveAt(index);
        if (delta != 0) priority.Insert(index + delta, id);
        SaveOrder();
    }

    private void SaveOrder()
    {
        ApplicationConfig.SaveSettings(Profile.OrderKey, string.Join(",", priority));
        RenderOrder();
        if (Profile.Enabled) TranslationHelper.UpdateTranslator();
    }

    private void AddFallback_Click(object sender, RoutedEventArgs e)
    {
        var profile = Selected();
        if (profile == null) { OrderStatus.Text = "请先在上方选择已保存的模型。"; return; }
        if (priority.Contains(profile.Id)) { OrderStatus.Text = "此配置已在列表中。"; return; }
        priority.Add(profile.Id);
        SaveOrder();
    }

    private void Fallback_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        ApplicationConfig.SaveSettings(Profile.EnabledKey, FallbackEnabled.IsOn ? "true" : "false");
        ApplicationConfig.SaveSettings(Profile.OrderKey, string.Join(",", priority));
        RenderOrder();
        TranslationHelper.UpdateTranslator();
    }

    private void RefreshProfiles(Profile selected = null)
    {
        Profiles.ItemsSource = saved.Select(p => p.Label).ToList();
        Profiles.SelectedIndex = selected == null ? -1 : saved.IndexOf(selected);
    }

    private static Profile Validate(string url, string model, string endpoint)
    {
        url = url?.Trim().TrimEnd('/');
        model = model?.Trim();
        endpoint = string.IsNullOrWhiteSpace(endpoint) ? "/chat/completions" : endpoint.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && uri.Scheme != "http") || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 || string.IsNullOrWhiteSpace(model) ||
            endpoint.Contains('?') || endpoint.Contains('#') || endpoint.Contains("://"))
            throw new FormatException("请检查模型、地址和接口路径，密钥只能填写在密钥栏。");
        return new Profile(Guid.NewGuid().ToString("N"), url, model, endpoint);
    }

    private Profile CurrentProfile() => Validate(CustomAI_BaseUrl.Text, CustomAI_Model.Text, CustomAI_Endpoint.Text);

    private void Persist(Profile profile, string key)
    {
        ApplicationConfig.SaveSettings("AI_Profile_" + profile.Id, JsonConvert.SerializeObject(profile));
        ApplicationConfig.SaveSettings("AI_Key_" + profile.Id, key);
        var next = saved.Where(p => p.Id != profile.Id).Append(profile).ToList();
        ApplicationConfig.SaveSettings(IndexKey, string.Join(",", next.Select(p => p.Id)));
        saved.Clear();
        saved.AddRange(next);
        RefreshProfiles(profile);
        if (Profile.Enabled && priority.Contains(profile.Id)) TranslationHelper.UpdateTranslator();
    }

    private void SaveProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = CurrentProfile();
            var previous = saved.FirstOrDefault(x => x.BaseUrl == p.BaseUrl && x.Model == p.Model && x.Endpoint == p.Endpoint);
            if (previous != null) p = p with { Id = previous.Id };
            Persist(p, CustomAI_ApiKey.Password);
            ProfileStatus.Text = previous == null ? "已保存到本机" : "已更新同地址、路径和模型的配置";
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; }
    }

    private Profile Selected()
    {
        if (Profiles.SelectedIndex >= 0) return saved[Profiles.SelectedIndex];
        ProfileStatus.Text = "请先选择一条已保存的配置。";
        return null;
    }

    private void ApplyProfile(object sender, RoutedEventArgs e)
    {
        var p = Selected();
        if (p == null) return;
        _loaded = false;
        try
        {
            ApplicationConfig.SaveSettings("CustomAI_ApiKey", ApplicationConfig.GetSettings("AI_Key_" + p.Id) ?? "");
            ApplicationConfig.SaveSettings("CustomAI_BaseUrl", p.BaseUrl);
            ApplicationConfig.SaveSettings("CustomAI_Model", p.Model);
            ApplicationConfig.SaveSettings("CustomAI_Endpoint", p.Endpoint);
            LoadCustomAIFields();
            if (!Profile.Enabled) TranslationHelper.UpdateTranslator();
            ProfileStatus.Text = Profile.Enabled ? "已载入编辑，调用顺序不变。" : $"已应用 {p.Label}";
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; }
        finally { _loaded = true; }
    }

    private async void DeleteProfile(object sender, RoutedEventArgs e)
    {
        var p = Selected();
        if (p == null) return;
        if (priority.Contains(p.Id))
        {
            ProfileStatus.Text = "请先将此配置移出降级列表。";
            return;
        }
        var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
            XamlRoot = XamlRoot, Title = "移除已保存的配置？", Content = p.Label,
            PrimaryButtonText = "移除", CloseButtonText = "取消"
        };
        if (await dialog.ShowAsync() != Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary) return;
        saved.Remove(p);
        ApplicationConfig.SaveSettings(IndexKey, string.Join(",", saved.Select(x => x.Id)));
        ApplicationConfig.Remove("AI_Key_" + p.Id);
        ApplicationConfig.Remove("AI_Profile_" + p.Id);
        RefreshProfiles();
        ProfileStatus.Text = "已移除保存的副本，当前使用的设置不变。";
    }

    private async void ExportProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = CurrentProfile();
            var key = CustomAI_ApiKey.Password;
            if (!string.IsNullOrEmpty(key) && (p.BaseUrl.Contains(key) || p.Model.Contains(key) || p.Endpoint.Contains(key)))
                throw new FormatException("请从地址、模型名和路径中移除密钥后再导出。");
            var picker = new FileSavePicker { SuggestedFileName = "WT-Model" };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, ((App)Application.Current).SettingsHandle);
            picker.FileTypeChoices.Add("JSON", new[] { ".json" });
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var data = new { p.BaseUrl, p.Model, p.Endpoint };
            await FileIO.WriteTextAsync(file, JsonConvert.SerializeObject(data, Formatting.Indented));
            ProfileStatus.Text = "已导出当前配置，不含密钥和提示词。";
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
            var p = Validate(data?.BaseUrl, data?.Model, data?.Endpoint);
            if (saved.Any(x => x.BaseUrl == p.BaseUrl && x.Model == p.Model && x.Endpoint == p.Endpoint))
            {
                ProfileStatus.Text = "本机已有相同配置，未覆盖原密钥。";
                return;
            }
            Persist(p, "");
            ProfileStatus.Text = $"已导入 {p.Label}，请核对地址后再应用。";
        }
        catch (JsonException) { ProfileStatus.Text = "无法识别模型配置文件。"; }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; }
    }
}
