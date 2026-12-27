using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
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

    private sealed record Profile(string Id, string BaseUrl, string Model, string Endpoint)
    {
        public string Label => $"{Model} · {BaseUrl}{Endpoint}";
    }

    private void LoadProfiles()
    {
        saved.Clear();
        foreach (var id in (ApplicationConfig.GetSettings(IndexKey) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var json = ApplicationConfig.GetSettings("AI_Profile_" + id);
            if (json == null) continue;
            try
            {
                var profile = JsonConvert.DeserializeObject<Profile>(json);
                if (profile?.Id == id) saved.Add(profile);
            }
            catch (JsonException) { ProfileStatus.Text = "有配置损坏，已跳过。"; }
        }
        RefreshProfiles();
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
            TranslationHelper.UpdateTranslator();
            ProfileStatus.Text = $"已应用 {p.Label}";
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; }
        finally { _loaded = true; }
    }

    private async void DeleteProfile(object sender, RoutedEventArgs e)
    {
        var p = Selected();
        if (p == null) return;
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
