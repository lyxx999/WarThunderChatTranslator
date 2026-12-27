using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WarThunderChatTranslator.Helpers;

namespace WarThunderChatTranslator.Dialogs;

public sealed partial class ModelDialog : ContentDialog
{
    internal Action<ModelProfile, string> Commit { get; set; }
    private readonly string id;

    internal ModelDialog(ModelProfile existing = null)
    {
        InitializeComponent();
        id = existing?.Id ?? Guid.NewGuid().ToString("N");
        Title = existing != null ? "编辑模型" : "添加模型";
        PrimaryButtonText = existing == null ? "添加" : "保存";
        ModelName.Text = existing?.IsBuiltIn == true ? "" : existing?.Model ?? "";
        Address.Text = existing?.BaseUrl ?? "";
        PathBox.Text = ModelProfile.NormalizePath(existing?.Endpoint);
        Secret.Password = existing?.Key ?? "";
        UseModel.IsOn = existing?.Enabled ?? true;
        ServiceType.SelectionChanged += (_, _) =>
        {
            var custom = Provider == "CustomAI";
            AiFields.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            Hint.Text = custom ? "支持 OpenAI 兼容接口。只向可信服务发送游戏消息。"
                : "无需密钥。轮到此服务时，会将聊天原文发送给该服务，不附带 AI 提示词或词库。";
        };
        foreach (ComboBoxItem item in ServiceType.Items)
            if ((string)item.Tag == (existing?.Provider ?? "CustomAI")) ServiceType.SelectedItem = item;
        Address.TextChanged += (_, _) =>
        {
            if (Secret.Password.Length == 0 || Address.Text.Trim().TrimEnd('/') == existing?.BaseUrl) return;
            Secret.Password = "";
            Hint.Text = "地址已更改，请按需重新填写密钥。";
        };
    }

    private string Provider => (string)((ComboBoxItem)ServiceType.SelectedItem).Tag;

    private void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        try
        {
            if (Provider != "CustomAI")
            {
                Commit(ModelProfile.BuiltIn(id, Provider, UseModel.IsOn), null);
                return;
            }
            var url = Address.Text.Trim().TrimEnd('/');
            var model = ModelName.Text.Trim();
            var path = ModelProfile.NormalizePath(PathBox.Text);
            if (model.Length == 0) throw new FormatException("请填写模型名称。");
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "https" && uri.Scheme != "http") || uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0 || url.Contains('\\'))
                throw new FormatException("请输入 HTTP 或 HTTPS 地址，不要包含账号、密钥或查询参数。");
            if (path.Contains('?') || path.Contains('#') || path.Contains("://") || path.Contains('\\'))
                throw new FormatException("接口路径应类似 /chat/completions。");
            Commit(new ModelProfile(id, url, model, path, UseModel.IsOn), Secret.Password);
        }
        catch (Exception ex)
        {
            args.Cancel = true;
            Hint.Text = ex.Message;
        }
    }
}
