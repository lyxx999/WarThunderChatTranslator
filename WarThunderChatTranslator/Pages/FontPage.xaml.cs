using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Dialogs;
using WarThunderChatTranslator.Helpers;
using WarThunderChatTranslator.Entities;
using Windows.UI;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Shapes;

namespace WarThunderChatTranslator.Pages
{
    public sealed partial class FontPage : Page
    {
        public Brush AllyPreviewBrush { get; set; }
        public Brush SelfTeamPreviewBrush { get; set; }
        public Brush SquadPreviewBrush { get; set; }
        public Brush EnemyPreviewBrush { get; set; }
        public Brush SystemPreviewBrush { get; set; }
        public Brush NeutralPreviewBrush { get; set; }
        public Brush CoordPreviewBrush { get; set; }
        public Brush OutlinePreviewBrush { get; set; }

        /// <summary>描边滑块与数字输入框互相回写，用此标记阻止事件成环。</summary>
        private bool _syncingOutlineWidth;

        /// <summary>行间距滑块与数字输入框的回写防环标记。</summary>
        private bool _syncingLineSpacing;


        public FontPage()
        {
            InitializeComponent();
            InitializeFontColors();
            LoadPlayerRules();
            LoadFontFamilies();

            TextOpacitySlider.Value = ApplicationConfig.TextOpacityPercent;
            TextOpacityToggle.IsOn = ApplicationConfig.UnifiedTextOpacity;
            UpdateTextOpacityControls();
            TextOpacityToggle.Toggled += (_, _) =>
            {
                ApplicationConfig.SaveSettings("UnifiedTextOpacity", TextOpacityToggle.IsOn ? "true" : "false");
                UpdateTextOpacityControls();
                NotifyFloatWindow();
            };
            TextOpacitySlider.ValueChanged += (_, _) =>
            {
                ApplicationConfig.SaveSettings("TextOpacityPercent", TextOpacitySlider.Value.ToString("0", CultureInfo.InvariantCulture));
                UpdateTextOpacityControls();
                NotifyFloatWindow();
            };

            // lambda 接线（WinAppSDK 1.5 中 Slider/ToggleSwitch 事件参数类型不便显式引用）
            OutlineToggle.Toggled += (s, e) => OnOutlineToggled();
            OutlineWidthSlider.ValueChanged += (s, e) => OnOutlineWidthChanged();
            LineSpacingSlider.ValueChanged += (s, e) => OnLineSpacingChanged();
        }

        private void UpdateTextOpacityControls()
        {
            TextOpacityCard.Visibility = TextOpacityToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
            TextOpacityValue.Text = $"{TextOpacitySlider.Value:0}%";
        }

        private sealed class PlayerRuleRow
        {
            internal readonly TextBox Pattern = new() { PlaceholderText = "昵称正则，如 ^Ace_77$", MaxLength = 160 };
            internal readonly ComboBox Role = new() { Width = 126, ItemsSource = new[] { "自定义", "玩家本人", "小队队友" } };
            internal readonly Rectangle Swatch = new() { Width = 30, Height = 30 };
            internal readonly Button Pick = new() { Content = "选择颜色" };
            internal readonly Button Reset = new() { Content = new FontIcon { Glyph = "\uE72C", FontSize = 14 } };
            internal readonly TextBlock Status = new() { TextWrapping = TextWrapping.Wrap, Opacity = .8, FontSize = 12 };
            internal readonly Grid Card = new() { Padding = new Thickness(14, 10, 14, 10), RowSpacing = 6, ColumnSpacing = 10,
                CornerRadius = new CornerRadius(6), Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] };
            internal PlayerStyle Style;
            internal string Saved;
        }

        private readonly List<PlayerRuleRow> playerRows = new();

        private void LoadPlayerRules()
        {
            var saved = ApplicationConfig.GetSettings("PlayerColorRules") ?? "";
            foreach (var line in saved.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (PlayerColors.TryRead(line, out var style, out var pattern)) CreatePlayerRow(style, pattern);
            RefreshPlayerPreview();
        }

        private void AddPlayer_Click(object sender, RoutedEventArgs e)
        {
            var row = playerRows.FirstOrDefault(r => string.IsNullOrWhiteSpace(r.Pattern.Text))
                ?? CreatePlayerRow(new PlayerStyle(PlayerRole.Custom), "");
            RefreshPlayerPreview();
            row.Pattern.DispatcherQueue.TryEnqueue(() =>
            {
                row.Pattern.Focus(FocusState.Programmatic);
                row.Pattern.StartBringIntoView();
            });
        }

        private PlayerRuleRow CreatePlayerRow(PlayerStyle style, string pattern)
        {
            var row = new PlayerRuleRow { Style = style, Saved = pattern.Length == 0 ? null : PlayerColors.Format(style, pattern) };
            row.Pattern.Text = pattern;
            row.Role.SelectedIndex = (int)style.Role;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row.Role, "玩家性质");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row.Pattern, "昵称正则");
            ToolTipService.SetToolTip(row.Role, "玩家性质");
            ToolTipService.SetToolTip(row.Reset, "恢复该性质的默认颜色");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row.Reset, "恢复默认颜色");
            var remove = new Button { Content = "删除规则" };
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            controls.Children.Add(row.Swatch);
            controls.Children.Add(row.Pick);
            controls.Children.Add(row.Reset);
            controls.Children.Add(remove);

            var card = row.Card;
            card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < 3; i++) card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            card.Children.Add(row.Pattern);
            card.Children.Add(row.Role);
            card.Children.Add(controls);
            card.Children.Add(row.Status);
            Grid.SetColumn(row.Role, 1);
            Grid.SetColumnSpan(row.Status, 3);
            void Arrange(bool narrow)
            {
                Grid.SetRow(controls, narrow ? 1 : 0);
                Grid.SetColumn(controls, narrow ? 0 : 2);
                Grid.SetColumnSpan(controls, narrow ? 3 : 1);
                Grid.SetRow(row.Status, narrow ? 2 : 1);
            }
            Arrange(true);
            card.SizeChanged += (_, args) => Arrange(args.NewSize.Width < 630);
            row.Pattern.TextChanged += (_, _) => PreviewRow(row);
            row.Pattern.LostFocus += (_, _) => CommitRow(row);
            row.Pattern.KeyDown += (_, args) =>
            {
                if (args.Key != Windows.System.VirtualKey.Enter) return;
                CommitRow(row);
                args.Handled = true;
            };
            row.Role.SelectionChanged += (_, _) =>
            {
                if (row.Role.SelectedIndex < 0 || (int)row.Style.Role == row.Role.SelectedIndex) return;
                row.Style = new PlayerStyle((PlayerRole)row.Role.SelectedIndex);
                CommitRow(row);
            };
            row.Reset.Click += (_, _) =>
            {
                row.Style = new PlayerStyle(row.Style.Role);
                CommitRow(row);
            };
            row.Pick.Click += async (_, _) =>
            {
                var dialog = new ColorPickerDialog(PlayerColor(row.Style), false)
                {
                    XamlRoot = XamlRoot,
                    Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                var c = dialog.pickerColor;
                row.Style = row.Style with { Override = $"#{c.R:X2}{c.G:X2}{c.B:X2}" };
                CommitRow(row);
            };
            remove.Click += (_, _) => RemoveRow(row);
            playerRows.Add(row);
            PlayerRows.Children.Add(row.Card);
            PreviewRow(row);
            return row;
        }

        private Color PlayerColor(PlayerStyle style)
        {
            var hex = style.NameColor(ApplicationConfig.GetSettings("SystemFontColor") ?? "#FFD4A017",
                ApplicationConfig.GetSettings("SquadFontColor") ?? "#FF0FFF0E", value => value);
            return ToColor(hex.Length == 7 ? "FF" + hex.Substring(1) : hex);
        }

        private static string RuleText(PlayerRuleRow row) => PlayerColors.Format(row.Style, row.Pattern.Text);

        private bool PreviewRow(PlayerRuleRow row)
        {
            row.Pick.IsEnabled = row.Reset.IsEnabled = row.Style.Role != PlayerRole.Squadmate;
            var color = PlayerColor(row.Style);
            row.Swatch.Fill = new SolidColorBrush(color);
            var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            var hint = row.Style.Role switch
            {
                PlayerRole.Self => (row.Style.Override == null ? "昵称跟随系统色" : "昵称使用指定色") +
                    "。频道标识跟随昵称。友军正文区分手打和无线电，所有人正文用中性色，小队正文用小队色",
                PlayerRole.Squadmate => "所有频道的标识、昵称和正文跟随「小队文本颜色」",
                _ => "仅调整小队频道以外的频道标识和昵称"
            };
            if (string.IsNullOrWhiteSpace(row.Pattern.Text))
            {
                row.Status.Text = hex + (row.Saved == null ? " · 待填写" : " · 不能为空，原规则仍生效");
                return false;
            }
            var line = RuleText(row);
            try { PlayerColors.Parse(line); }
            catch (FormatException)
            {
                row.Status.Text = "正则无效，未保存";
                return false;
            }
            row.Status.Text = $"{hex} · {hint}" + (line == row.Saved ? "" : " · 未保存");
            return true;
        }

        private void CommitRow(PlayerRuleRow row)
        {
            if (!playerRows.Contains(row) || !PreviewRow(row)) return;
            var next = RuleText(row);
            if (next != row.Saved) SaveRow(row, next);
        }

        private void RemoveRow(PlayerRuleRow row)
        {
            if (row.Saved != null && !SaveRow(row, null)) return;
            playerRows.Remove(row);
            PlayerRows.Children.Remove(row.Card);
            RefreshPlayerPreview();
        }

        // Keep other rows' last valid values, even when a draft is empty or invalid.
        private bool SaveRow(PlayerRuleRow row, string next)
        {
            var lines = playerRows.Select(r => r == row ? next : r.Saved).Where(s => s != null);
            var text = string.Join("\n", lines);
            try
            {
                var rules = PlayerColors.Parse(text);
                ApplicationConfig.SaveSettings("PlayerColorRules", text);
                ChatService.SetColors(rules);
            }
            catch (FormatException ex) { row.Status.Text = ex.Message; return false; }
            catch (Exception) { row.Status.Text = "保存失败，请重试"; return false; }
            row.Saved = next;
            Preview.EditedStyle = next == null ? null : row.Style;
            PreviewRow(row);
            if (next != null) RefreshPlayerPreview();
            NotifyFloatWindow(refreshPreview: false);
            return true;
        }

        private void PlayerSample_Changed(object sender, TextChangedEventArgs e) => RefreshPlayerPreview();

        private void RefreshPlayerPreview()
        {
            if (PlayerRuleStatus == null) return;
            AddPlayerButton.IsEnabled = playerRows.Count < 50;
            TestPlayerCard.Visibility = playerRows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            string name = playerRows.Count == 0 ? "" : PlayerSample.Text.Trim();
            Preview?.Refresh(name);
            var style = ChatService.StyleFor(name);
            PlayerRuleStatus.ClearValue(TextBlock.ForegroundProperty);
            if (style == null)
            {
                PlayerRuleStatus.Text = name.Length == 0 ? $"已保存 {playerRows.Count(r => r.Saved != null)} 条规则" : "未匹配，按频道和阵营配色";
                return;
            }
            var color = PlayerColor(style);
            PlayerRuleStatus.Text = $"{name}  #{color.R:X2}{color.G:X2}{color.B:X2}";
            PlayerRuleStatus.Foreground = new SolidColorBrush(color);
        }

        private void InitializeFontColors()
        {
            AllyPreviewBrush = new SolidColorBrush(GetFontColor("AllyFontColor"));
            SelfTeamPreviewBrush = new SolidColorBrush(GetFontColor("SelfTeamFontColor"));
            SquadPreviewBrush = new SolidColorBrush(GetFontColor("SquadFontColor"));
            EnemyPreviewBrush = new SolidColorBrush(GetFontColor("EnemyFontColor"));
            SystemPreviewBrush = new SolidColorBrush(GetFontColor("SystemFontColor"));
            NeutralPreviewBrush = new SolidColorBrush(GetFontColor("NeutralFontColor"));
            CoordPreviewBrush = new SolidColorBrush(GetFontColor("CoordFontColor"));
            OutlinePreviewBrush = new SolidColorBrush(GetFontColor("FloatWindow_OutlineColor"));
        }

        private Color GetFontColor(string settingKey)
        {
            string colorString = ApplicationConfig.GetSettings(settingKey);
            return ToColor(colorString);
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            FontSizePanel.Value = ParseDouble(ApplicationConfig.GetSettings("FontSize"), 16);
            FontStylePanel.SelectedIndex = GetFontStyleIndex(ApplicationConfig.GetSettings("FontStyle"));
            OutlineToggle.IsOn = ParseBool(ApplicationConfig.GetSettings("FloatWindow_Outline"));
            OutlineWidthSlider.Value = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_OutlineWidth"), 1);
            SyncOutlineWidthInput();
            LineSpacingSlider.Value = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_LineSpacing"), 4);
            SyncLineSpacingInput();
        }

        private void SyncOutlineWidthInput()
        {
            if (_syncingOutlineWidth)
            {
                return;
            }
            _syncingOutlineWidth = true;
            try
            {
                // 显示"真正落盘"的取值（保存按一位小数取整）
                OutlineWidthInput.Value = Math.Round(OutlineWidthSlider.Value, 1);
            }
            finally
            {
                _syncingOutlineWidth = false;
            }
        }

        /// <summary>
        /// 数字输入框 → 滑块：支持手动键入描边宽度。只写滑块，
        /// 保存与应用统一走 Slider.ValueChanged 那一条路径；回写触发的回调用标记挡掉。
        /// </summary>
        private void OutlineWidthInput_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (double.IsNaN(args.NewValue) || _syncingOutlineWidth)
            {
                return;
            }
            OutlineWidthSlider.Value = args.NewValue;
        }

        private void OnOutlineToggled()
        {
            ApplicationConfig.SaveSettings("FloatWindow_Outline",
                OutlineToggle.IsOn ? "true" : "false");
            NotifyFloatWindow();
        }

        private void OnOutlineWidthChanged()
        {
            SyncOutlineWidthInput();
            ApplicationConfig.SaveSettings("FloatWindow_OutlineWidth",
                OutlineWidthSlider.Value.ToString("0.0", CultureInfo.InvariantCulture));
            NotifyFloatWindow();
        }

        private void OutlineWidthResetButton_Click(object sender, RoutedEventArgs e)
        {
            // 已在默认值时 ValueChanged 不触发，手动补一次写入
            if (OutlineWidthSlider.Value == 1)
            {
                OnOutlineWidthChanged();
            }
            else
            {
                OutlineWidthSlider.Value = 1;
            }
        }

        private void SyncLineSpacingInput()
        {
            if (_syncingLineSpacing)
            {
                return;
            }
            _syncingLineSpacing = true;
            try
            {
                LineSpacingInput.Value = Math.Round(LineSpacingSlider.Value, 1);
            }
            finally
            {
                _syncingLineSpacing = false;
            }
        }

        /// <summary>
        /// 数字输入框 → 滑块：支持手动键入行间距。只写滑块，
        /// 保存与应用统一走 Slider.ValueChanged 那一条路径。
        /// </summary>
        private void LineSpacingInput_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (double.IsNaN(args.NewValue) || _syncingLineSpacing)
            {
                return;
            }
            LineSpacingSlider.Value = args.NewValue;
        }

        private void OnLineSpacingChanged()
        {
            SyncLineSpacingInput();
            ApplicationConfig.SaveSettings("FloatWindow_LineSpacing",
                LineSpacingSlider.Value.ToString("0.0", CultureInfo.InvariantCulture));
            NotifyFloatWindow();
        }

        private void LineSpacingResetButton_Click(object sender, RoutedEventArgs e)
        {
            // 已在默认值时 ValueChanged 不触发，手动补一次写入
            if (LineSpacingSlider.Value == 4)
            {
                OnLineSpacingChanged();
            }
            else
            {
                LineSpacingSlider.Value = 4;
            }
        }

        private static bool ParseBool(string value)
        {
            return bool.TryParse(value, out bool b) && b;
        }

        private static double ParseDouble(string value, double fallback)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) && v >= 0)
            {
                return v;
            }
            return fallback;
        }

        private int GetFontStyleIndex(string fontStyle)
        {
            // 与 ComboBox 四项一一对应：误映射会让读回时把「加粗」降级成「粗体」并写回设置
            switch ((fontStyle ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "lighter": return 0;
                case "bold": return 2;
                case "bolder": return 3;
                default: return 1;
            }
        }

        private void LoadFontFamilies()
        {
            const string native = FloatWindow.FloatWindow.NativeFontName;
            var names = FontHelper.GetFontFamilies().Select(font => font.Source).Prepend(native).ToList();
            FontFamilyPanel.ItemsSource = names;
            FontFamilyPanel.SelectedItem = ApplicationConfig.GetSettings("FontFamily") ?? native;
        }

        private void FontFamilyPanel_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FontFamilyPanel.SelectedItem is string name && name != ApplicationConfig.GetSettings("FontFamily"))
            {
                ApplicationConfig.SaveSettings("FontFamily", name);
                NotifyFloatWindow();
            }
        }

        private void FontSizePanel_TextChanged(object sender, NumberBoxValueChangedEventArgs e)
        {
            if (double.IsNaN(FontSizePanel.Value))
            {
                return;
            }
            ApplicationConfig.SaveSettings("FontSize", FontSizePanel.Value.ToString(CultureInfo.InvariantCulture));
            NotifyFloatWindow();
        }

        private void FontStylePanel_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FontStylePanel.SelectedItem is ComboBoxItem selectedItem)
            {
                ApplicationConfig.SaveSettings("FontStyle", selectedItem.Tag.ToString());
                NotifyFloatWindow();
            }
        }

        /// <summary>字体/字号/字重/颜色改动都要让浮窗立刻重排重绘。</summary>
        private void NotifyFloatWindow(bool refreshPreview = true)
        {
            if (refreshPreview) Preview?.Refresh();
            WarThunderChatTranslator.FloatWindow.FloatWindowController.Instance?.ApplySettings();
        }

        public static Color ToColor(string color)
        {
            color = Regex.Replace(color.TrimStart('#').ToLower(), "[g-z]", "");
            int alpha = Convert.ToInt32(color.Substring(0, 2), 16);
            int red = Convert.ToInt32(color.Substring(2, 2), 16);
            int green = Convert.ToInt32(color.Substring(4, 2), 16);
            int blue = Convert.ToInt32(color.Substring(6, 2), 16);
            return Color.FromArgb((byte)alpha, (byte)red, (byte)green, (byte)blue);
        }

        private async void OnColorButtonClick(string settingKey, Shape preview, Action<Brush> setBrush)
        {
            var dialog = new ColorPickerDialog(GetFontColor(settingKey))
            {
                XamlRoot = XamlRoot,
                Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                SetColor(settingKey, dialog.pickerColor.ToString(), preview, setBrush);
        }

        private void Ally_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("AllyFontColor", AllyColorPreview, b => AllyPreviewBrush = b);

        private void SelfTeam_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("SelfTeamFontColor", SelfTeamColorPreview, b => SelfTeamPreviewBrush = b);

        private void Squad_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("SquadFontColor", SquadColorPreview, b => SquadPreviewBrush = b);

        private void Enemy_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("EnemyFontColor", EnemyColorPreview, b => EnemyPreviewBrush = b);

        private void System_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("SystemFontColor", SystemColorPreview, b => SystemPreviewBrush = b);

        private void Neutral_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("NeutralFontColor", NeutralColorPreview, b => NeutralPreviewBrush = b);

        private void Coord_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("CoordFontColor", CoordColorPreview, b => CoordPreviewBrush = b);

        private void Outline_Button_Click(object sender, RoutedEventArgs e) =>
            OnColorButtonClick("FloatWindow_OutlineColor", OutlineColorPreview, b => OutlinePreviewBrush = b);

        // ---------- 颜色恢复默认（默认值与 App.InitializeDefaultSettings 一致） ----------

        private void Ally_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("AllyFontColor", "#FF527AFF", AllyColorPreview, b => AllyPreviewBrush = b);

        private void SelfTeam_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("SelfTeamFontColor", PlayerStyle.SelfTeamDefault, SelfTeamColorPreview, b => SelfTeamPreviewBrush = b);

        private void Squad_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("SquadFontColor", "#FF0FFF0E", SquadColorPreview, b => SquadPreviewBrush = b);

        private void Enemy_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("EnemyFontColor", "#FFF25A54", EnemyColorPreview, b => EnemyPreviewBrush = b);

        private void System_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("SystemFontColor", "#FFD4A017", SystemColorPreview, b => SystemPreviewBrush = b);

        private void Neutral_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("NeutralFontColor", "#FFC0C0C0", NeutralColorPreview, b => NeutralPreviewBrush = b);

        private void Coord_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("CoordFontColor", PlayerStyle.CoordDefault, CoordColorPreview, b => CoordPreviewBrush = b);

        private void OutlineColor_Reset_Click(object sender, RoutedEventArgs e) =>
            SetColor("FloatWindow_OutlineColor", "#FFFFFFFF", OutlineColorPreview, b => OutlinePreviewBrush = b);

        private void SetColor(string settingKey, string hex, Shape preview, Action<Brush> setBrush)
        {
            var brush = new SolidColorBrush(ToColor(hex));
            ApplicationConfig.SaveSettings(settingKey, hex);
            setBrush(brush);
            preview.Fill = brush;
            RefreshPalette(settingKey);
        }

        private void RefreshPalette(string settingKey)
        {
            bool refreshRules = settingKey is "SystemFontColor" or "SquadFontColor";
            if (refreshRules)
            {
                var role = settingKey == "SquadFontColor" ? PlayerRole.Squadmate : PlayerRole.Self;
                foreach (var row in playerRows.Where(r => r.Style.Role == role))
                    PreviewRow(row);
                RefreshPlayerPreview();
            }
            NotifyFloatWindow(refreshPreview: !refreshRules);
        }

    }
}
