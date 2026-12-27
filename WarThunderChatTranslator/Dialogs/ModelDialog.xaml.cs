using System;
using Microsoft.UI.Xaml.Controls;
using WarThunderChatTranslator.Helpers;

namespace WarThunderChatTranslator.Dialogs;

public sealed partial class ModelDialog : ContentDialog
{
    internal Action<ModelProfile, string> Commit { get; set; }
    private readonly string id;

    internal ModelDialog(ModelProfile existing = null, ModelProfile imported = null)
    {
        InitializeComponent();
        var source = existing ?? imported;
        id = existing?.Id ?? Guid.NewGuid().ToString("N");
        Title = existing != null ? "编辑模型" : imported != null ? "导入模型" : "添加模型";
        PrimaryButtonText = existing == null ? "添加" : "保存";
        ModelName.Text = source?.Model ?? "";
        Address.Text = source?.BaseUrl ?? "";
        PathBox.Text = ModelProfile.NormalizePath(source?.Endpoint);
        Secret.Password = existing?.Key ?? "";
        UseModel.IsOn = existing?.Enabled ?? (imported == null);
        Hint.Text = imported != null ? "导入的模型默认关闭，请核对地址后再启用。"
            : "支持 OpenAI 兼容接口。只向可信服务发送游戏消息。";
        Address.TextChanged += (_, _) =>
        {
            if (Secret.Password.Length == 0 || Address.Text.Trim().TrimEnd('/') == source?.BaseUrl) return;
            Secret.Password = "";
            Hint.Text = "地址已更改，请按需重新填写密钥。";
        };
    }

    private void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        try
        {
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
