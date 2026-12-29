using System;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using WarThunderChatTranslator.Entities;
using WarThunderChatTranslator.Helpers;
using static WarThunderChatTranslator.Configurations.ApplicationConfig;

namespace WarThunderChatTranslator.Pages;

public sealed partial class ChatPreview : UserControl
{
    private string _sample = "";
    internal PlayerStyle EditedStyle { get; set; }

    public ChatPreview()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private static double Number(string key, double fallback) =>
        double.TryParse(GetSettings(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && double.IsFinite(n) ? n : fallback;

    public void Refresh(string sample = null)
    {
        bool unified = UnifiedTextOpacity;
        double textOpacity = unified ? TextOpacityPercent / 100.0 : 1;
        Brush ColorOf(string value, bool isText = true)
        {
            var hex = value?.TrimStart('#') ?? "";
            if (hex.Length == 6) hex = "FF" + hex;
            if (isText && unified && hex.Length == 8) hex = "FF" + hex.Substring(2);
            return new SolidColorBrush(hex.Length == 8 && uint.TryParse(hex, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out _) ? FontPage.ToColor(hex) : Microsoft.UI.Colors.White);
        }

        if (sample != null && _sample != sample.Trim())
        {
            _sample = sample.Trim();
            PreviewScroll.ChangeView(null, 0, null, true);
        }
        var normal = ColorOf(GetSettings("NeutralFontColor"));
        var ally = ColorOf(GetSettings("AllyFontColor"));
        var selfTeam = ColorOf(GetSettings("SelfTeamFontColor") ?? PlayerStyle.SelfTeamDefault);
        var enemy = ColorOf(GetSettings("EnemyFontColor"));
        var system = ColorOf(GetSettings("SystemFontColor"));
        var coord = ColorOf(GetSettings("CoordFontColor") ?? PlayerStyle.CoordDefault);
        var size = Math.Clamp(Number("FontSize", 16), 1, 150);
        var spacing = Number("FloatWindow_LineSpacing", 4);
        var opacity = Math.Clamp(Number("FloatWindow_Opacity", 40), 0, 100);
        var tags = GetSettings("FloatWindow_ShowChannelTag") != "false";
        var original = GetSettings("FloatWindow_ShowOriginal") == "true";
        var stroke = GetSettings("FloatWindow_Outline") == "true" ? Number("FloatWindow_OutlineWidth", 1) : 0;
        var outline = ColorOf(GetSettings("FloatWindow_OutlineColor"), isText: false);
        var nameSetting = GetSettings("FontFamily") ?? FloatWindow.FloatWindow.NativeFontName;
        bool native = nameSetting == FloatWindow.FloatWindow.NativeFontName;
        var family = new FontFamily(native ? "Microsoft YaHei" : nameSetting);
        var weight = GetSettings("FontStyle") switch
        {
            "lighter" => FontWeights.Light, "bold" => FontWeights.Bold,
            "bolder" => FontWeights.ExtraBold, _ => FontWeights.Normal
        };
        var latin = native ? new FontFamily(weight.Weight >= 700
            ? "ms-appx:///Assets/Fonts/PT_Sans-Web-Bold.ttf#PT Sans"
            : "ms-appx:///Assets/Fonts/PT_Sans-Web-Regular.ttf#PT Sans") : null;
        Lines.Children.Clear();
        Lines.Background = new SolidColorBrush(Microsoft.UI.Colors.Black) { Opacity = opacity / 100 };
        Details.Text = $"{size:0.#} px  ·  背景 {opacity:0}%";
        var squadColor = ColorOf(GetSettings("SquadFontColor") ?? PlayerStyle.SquadGreen);

        void Line(bool originalLine, params (string Text, Brush Color)[] parts)
        {
            double fontSize = originalLine ? 12 : size;
            var row = new Grid();
            var foreground = new Grid { Opacity = textOpacity };
            void Layer(double x, double y, Brush tint, double strength = 1)
            {
                var label = new TextBlock
                {
                    FontFamily = family, FontSize = fontSize, FontWeight = weight,
                    Opacity = strength,
                    LineHeight = Math.Max(1, fontSize + spacing),
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextWrapping = TextWrapping.Wrap,
                    RenderTransform = new TranslateTransform { X = x, Y = y }
                };
                foreach (var (text, color) in parts)
                {
                    if (text.Length == 0) continue;
                    if (!native)
                    {
                        label.Inlines.Add(new Run { Text = text, Foreground = tint ?? color });
                        continue;
                    }
                    var ink = strength < 1 && color is SolidColorBrush brush && brush.Color.A < 255
                        ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : color;
                    // Keep Chinese punctuation with YaHei and ASCII punctuation with PT Sans.
                    foreach (System.Text.RegularExpressions.Match span in
                        System.Text.RegularExpressions.Regex.Matches(text, @"[\u0000-\u052F]+|[^\u0000-\u052F]+"))
                        label.Inlines.Add(new Run { Text = span.Value, Foreground = tint ?? ink,
                            FontFamily = span.Value[0] <= 0x052F ? latin : family });
                }
                (tint == null ? foreground : row).Children.Add(label);
            }
            if (stroke > 0 && !originalLine)
                for (int i = 0; i < 8; i++)
                    Layer(stroke * Math.Cos(i * Math.PI / 4), stroke * Math.Sin(i * Math.PI / 4), outline);
            if (native && weight.Weight == 400 && !originalLine)
                Layer(1 / (XamlRoot?.RasterizationScale ?? 1), 0, null, .65);
            Layer(0, 0, null);
            row.Children.Add(foreground);
            Lines.Children.Add(row);
        }

        // 输入昵称时按实战匹配顺序预览。其余行用示例名，优先展示刚编辑的角色配色。
        PlayerStyle Example(PlayerRole role) =>
            EditedStyle?.Role == role ? EditedStyle : ChatService.Colors.FirstFor(role);

        string Alias(string nick) =>
            nick.Equals(_sample, StringComparison.OrdinalIgnoreCase) ? "Vega_5" : nick;

        void Player(string time, string mode, string nick, PlayerStyle style, Brush team,
            string body, string source)
        {
            var radio = FloatWindow.RadioMessages.IsRadio(source);
            var colors = PlayerStyle.Resolve(style, mode, radio, system, ally, selfTeam, normal, squadColor, value => ColorOf(value));
            var textColor = colors.Body ?? (radio ? team : normal);
            var prefix = new (string Text, Brush Color)[]
            {
                (time + " ", normal),
                (ChatMessage.FormatChannel(mode, tags), colors.Channel ?? team),
                (nick + ": ", colors.Name ?? team)
            };
            Line(false, prefix.Concat(ChatMessage.BodyParts(body, textColor, coord)).ToArray());
            if (original) Line(true, ChatMessage.BodyParts(source, textColor, coord).ToArray());
        }

        var self = Example(PlayerRole.Self) ?? new PlayerStyle(PlayerRole.Self);
        var squad = Example(PlayerRole.Squadmate) ?? new PlayerStyle(PlayerRole.Squadmate);
        bool testing = _sample.Length > 0;
        var first = testing ? ChatService.StyleFor(_sample) : self;
        var custom = Example(PlayerRole.Custom);
        var firstName = testing ? _sample : "北风";
        // 用同一昵称对照三个频道，显示实际生效的配色。
        Player("2:13", "友军", firstName, first, ally, "掩护我，敌人在 [B2]", "Cover me, enemy at [B2]");
        Player("2:14", "所有人", firstName, first, ally, "好险，差点被击中了！", "That was close!");
        Player("2:15", "小队", firstName, first, ally, "我去 [f4] 掩护。", "I'll cover [f4].");
        if (first?.Role != PlayerRole.Squadmate)
            Player("2:16", "小队", Alias("Fox_21"), squad, ally, "收到，我来掩护！", "Got it, covering you!");
        if (custom != null && first?.Role != PlayerRole.Custom)
            Player("2:17", "友军", Alias("Orion_9"), custom, ally, "我负责右侧。", "I'll watch the right.");
        // 未命中的测试昵称已在第一行展示普通友军色。
        if (first != null)
            Player("2:18", "友军", Alias("Ace_77"), null, ally, "左侧有敌人。", "Enemy on the left.");
        Player("2:19", "所有人", Alias("Falcon"), null, enemy, "打得漂亮！", "Nice shot!");
        Line(false, ("2:24 ", normal), ("系统: 我方已占领 A 点", system));
    }
}
