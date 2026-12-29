using System;
using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using WarThunderChatTranslator.Helpers;
using static WarThunderChatTranslator.Configurations.ApplicationConfig;

namespace WarThunderChatTranslator.Pages;

public sealed partial class ChatPreview : UserControl
{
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

        string name = string.IsNullOrWhiteSpace(sample) ? "Ace_77" : sample.Trim();
        var normal = ColorOf(GetSettings("NeutralFontColor"));
        var ally = ColorOf(GetSettings("AllyFontColor"));
        var enemy = ColorOf(GetSettings("EnemyFontColor"));
        var system = ColorOf(GetSettings("SystemFontColor"));
        var coord = ColorOf(GetSettings("CoordFontColor"));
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
        (Brush Name, Brush Body) Player(string nick)
        {
            var style = ChatService.StyleFor(nick);
            var player = style?.NameColor(system, value => ColorOf(value));
            return (player, style?.BodyColor(player, ally));
        }
        var first = Player(name);
        var second = Player("Falcon");
        var originalColor = ColorOf("#80FFFFFF");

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

        Line(false, ("2:14 ", normal), (tags ? "[队伍] " : "", first.Name ?? ally), (name + ": ", first.Name ?? ally),
            ("掩护我，敌人在 ", first.Body ?? normal), ("[B2]", coord));
        if (original) Line(true, ("Cover me, enemy at [B2]", first.Body ?? originalColor));
        Line(false, ("2:19 ", normal), (tags ? "[全体] " : "", second.Name ?? enemy), ("Falcon: ", second.Name ?? enemy), ("打得漂亮！", second.Body ?? normal));
        if (original) Line(true, ("Nice shot!", second.Body ?? originalColor));
        Line(false, ("2:24 ", normal), ("系统: 我方已占领 A 点", system));
    }
}
