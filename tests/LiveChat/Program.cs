using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WarThunderChatTranslator.Entities;
using WarThunderChatTranslator.FloatWindow;
using WarThunderChatTranslator.Helpers;

class LiveChatTests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    [STAThread]
    static void Main()
    {
        Pipeline().GetAwaiter().GetResult();
        FallbackTests().GetAwaiter().GetResult();
        var colors = PlayerColors.Parse("#ffa120 ^Ace_77$\r#00ff00 ^ace_.*\n#eeeeee ^北风$");
        Check(colors.Match("ace_77").Override == "#ffa120" && colors.Match("ACE_2").Override == "#00ff00" &&
              colors.Match("北风") == new PlayerStyle(PlayerRole.Custom, "#eeeeee") && colors.Match("Other") == null, "regex priority");
        foreach (var invalid in new[] { "#NONSEN ^Jack$", "#ffffff (unclosed" })
        {
            try { PlayerColors.Parse(invalid); throw new Exception("Invalid rule accepted"); }
            catch (FormatException) { Check(true, "invalid rule rejected"); }
        }

        var win = new FloatWindow { Left = -16000, Top = -16000, PlayerStyleFor = colors.Match };
        win.ApplySettings(4, .3, .4, true, true, true, 15, "Segoe UI", "normal",
            0, new FloatPalette(), true, "#FF101010", 1);
        var times = new[] { (1, "0:01"), (426, "7:06"), (3599, "59:59"), (3600, "1:00:00"),
            (4026, "1:07:06"), (4042, "1:07:22"), (86405, "24:00:05") };
        win.UpdateMessages(times.Select(t => new ChatMessage { Id=t.Item1, Time=t.Item1, Sender="Test", Msg="test" }).ToList());
        var rows = (ItemsControl)win.FindName("MessageList");
        Check(rows.Items.Cast<FloatMessageItem>().Select(row => row.Segments[0].Text)
            .SequenceEqual(times.Select(t => t.Item2 + " ")), "elapsed chat time before and after one hour");

        Check(ChatMessage.FormatChannel(" 友\t军 ", true) == "[友军] " &&
              ChatMessage.FormatChannel("所有人", true) == "[所有人] " &&
              ChatMessage.FormatChannel("其他频道", true) == "[其他频道] ",
              "channel keeps the game's mode and removes spacing tabs");
        Check(ChatMessage.FormatChannel(null, true) == "" && ChatMessage.FormatChannel(" \t", true) == "" &&
              ChatMessage.FormatChannel("友军", false) == "", "no tag for hidden or absent channel");
        Check(new[] { " 小\t队 ", "小隊", "sQuAd", "Отряд", "分隊" }.All(ChatMessage.IsSquadChannel) &&
              !new[] { null, "", "友军", "所有人", "Squadron", "小队聊天" }.Any(ChatMessage.IsSquadChannel),
              "localized squad mode uses complete channel names only");
        Check(new[] { "所\t有\t人", "所有人", "全部", " aLl ", "全員", "Все" }.All(ChatMessage.IsAllChannel) &&
              !new[] { null, "", "友军", "小队", "Allies", "所有人聊天" }.Any(ChatMessage.IsAllChannel),
              "all-chat recognizes localized names without mistaking allies for all");
        Check(new[] { " 友\t军 ", "隊伍", "tEaM", "Команда", "チーム" }.All(ChatMessage.IsTeamChannel) &&
              !new[] { null, "", "所有人", "小队", "Team chat", "友军聊天" }.Any(ChatMessage.IsTeamChannel),
              "team chat recognizes exact localized channel names");
        var samples = PlayerColors.Parse("self ^Pilot$\nsquad:#334455 ^Wing$\nsquad ^Mate$");
        Check(samples.FirstFor(PlayerRole.Self) == new PlayerStyle(PlayerRole.Self) &&
              samples.FirstFor(PlayerRole.Squadmate) == new PlayerStyle(PlayerRole.Squadmate) &&
              samples.Match("Wing") == samples.Match("Mate") &&
              samples.FirstFor(PlayerRole.Custom) == null && samples.Match("Mate").Override == null,
              "role examples use the first of each kind without changing nickname matching");

        var raw = new ChatMessage { Id=1, Time=34, Sender="Ace_77", Mode="Team", Msg="cover me [B2]" };
        var other = new ChatMessage { Id=2, Sender="Other", Msg="收到" };
        win.UpdateMessages(new[] {raw, other});
        win.UpdateLayout();
        var list = (ItemsControl)win.FindName("MessageList");
        var item = (FloatMessageItem)list.Items[0];
        Check(item.Line.Contains(raw.Msg) && item.OriginalVisibility == Visibility.Collapsed, "immediate source, no duplicate");
        Check(item.Segments.Single(s => s.Text.Contains("Ace_77")).Brush.ToString() == "#FFFFA120" &&
              item.Segments[0].Brush.ToString() != "#FFFFA120" &&
              item.Segments.Single(s => s.Text.Contains("[Team]")).Brush == item.PlayerBrush &&
              item.Segments.Single(s => s.Text.Contains("cover me")).Brush != item.PlayerBrush &&
              item.PlayerBrush.ToString() == "#FFFFA120" &&
              item.Segments.Single(s => s.Text == "[B2]").Brush.ToString() == "#FF969650" &&
              ((FloatMessageItem)list.Items[1]).PlayerBrush == null, "player channel and name only");
        Check(((Border)win.FindName("RootBorder")).Background.ToString() == "#66000000" &&
              item.Segments[0].Brush.ToString() == "#FFC0C0C0" &&
              ((FloatMessageItem)list.Items[1]).Segments[0].Brush.ToString() == "#FF527AFF",
              "game palette background, time and team");
        var second = list.Items[1];
        raw.TranslatedMessage = "掩护我 [B2]";
        win.UpdateTranslation(raw);
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_,_) => {timer.Stop(); frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
        Check(item.Line.Contains(raw.TranslatedMessage) && item.OriginalVisibility == Visibility.Visible &&
              item.OriginalLine == raw.Msg &&
              item.Segments.Single(s => s.Text.Contains("掩护我")).Brush != item.PlayerBrush, "row updated after fade, original retained");
        Check(item.OriginalSegments.First().Brush.ToString() == "#FF527AFF" &&
              item.OriginalSegments.Last().Text == "[B2]" && item.OriginalSegments.Last().Brush.ToString() == "#FF969650",
              "radio original uses team color but keeps its coordinate color after fade");
        Check(ReferenceEquals(second, list.Items[1]), "other row unchanged");
        win.UpdateMessages(new[] {
            new ChatMessage { Id=3, Sender="Ace_77", Mode="友军", Msg="空袭警报！", Radio=true },
            new ChatMessage { Id=4, Sender="Other", Mode="友军", Msg="收到！", Radio=true }
        });
        var radio = (FloatMessageItem)list.Items[0];
        var ally = (FloatMessageItem)list.Items[1];
        Check(radio.Segments[0].Brush == radio.PlayerBrush && radio.Segments[1].Brush == radio.PlayerBrush &&
              radio.Segments.Last().Brush == ally.Segments[0].Brush &&
              radio.Segments.Last().Brush != radio.PlayerBrush, "radio text retains team color");
        var palette = new FloatPalette { NeutralBrush = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromArgb(64, 10, 20, 30)) };
        var typed = new ChatMessage { Time=35, Sender="Other", Msg="watch left", TranslatedMessage="注意左边" };
        foreach (double? opacity in new double?[] { 0, .47, 1, null })
        {
            win.ApplySettings(4, .3, .2, true, true, true, 15, "Segoe UI", "normal",
                0, palette, true, "#44101010", 1, opacity);
            win.UpdateMessages(new[] { typed });
            var row = (FloatMessageItem)list.Items[0];
            var alpha = opacity.HasValue ? 255 : 64;
            Check(((Grid)win.FindName("ContentGrid")).Opacity == 1 && row.TextOpacity == (opacity ?? 1) &&
                ((TextBlock)win.FindName("Placeholder")).Opacity == (opacity ?? 1) &&
                ((System.Windows.Media.SolidColorBrush)((Border)win.FindName("RootBorder")).Background).Color.A == 51 &&
                ((System.Windows.Media.SolidColorBrush)row.Segments[0].Brush).Color.A == alpha &&
                ((SolidColorBrush)row.OriginalBrush).Color.A == alpha &&
                row.OriginalSegments.Single().Brush == row.Segments.Last().Brush &&
                ((System.Windows.Media.SolidColorBrush)row.OutlineColor).Color.A == 68,
                "text opacity " + (opacity?.ToString() ?? "restore") + ", outline and background unchanged");
        }
        win.ApplySettings(4, .3, .4, false, true, true, 16, "Microsoft YaHei", "normal",
            4, palette, true, "#44101010", 1);
        win.Width = 530;
        win.UpdateMessages(Enumerable.Range(1, 7).Select(i => new ChatMessage {
            Time = 31, Id = i, Mode = "友军", Sender = "Ace_77", Msg = "空袭警报！", Radio = true
        }).ToList());
        win.UpdateLayout();
        double Y(int i) => ((FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(i))
            .TranslatePoint(new Point(), list).Y;
        var pitch = (Y(6) - Y(0)) / 6;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(list).DpiScaleY;
        Console.WriteLine($"row pitch {pitch} DIP, {pitch * dpi} px at scale {dpi}");
        Check(Math.Abs(pitch - 20) < .51, "seven chat rows use spacing once");
        win.ApplySettings(4, .3, .4, false, true, true, 16, FloatWindow.NativeFontName, "normal",
            4, palette, false, "#44101010", 1);
        win.UpdateMessages(new[] { raw });
        var nativeRow = (FloatMessageItem)list.Items[0];
        Check(nativeRow.InkVisibility == Visibility.Visible && Math.Abs(nativeRow.InkOffset * dpi - 1) < .01,
            "native ink uses one physical pixel");
        Check(nativeRow.InkSegments.First().Brush == System.Windows.Media.Brushes.Transparent,
            "custom transparency is not doubled");
        var actualFont = System.Windows.Documents.TextElement.GetFontFamily(list);
        var drawing = new System.Windows.Media.DrawingGroup();
        using (var dc = drawing.Open())
        {
            var text = new System.Windows.Media.FormattedText("0:31 Ace 空袭警报",
                System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface(actualFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                16, System.Windows.Media.Brushes.White, dpi);
            dc.DrawText(text, new Point());
        }
        System.Collections.Generic.IEnumerable<System.Windows.Media.GlyphRunDrawing> Glyphs(System.Windows.Media.Drawing d)
        {
            if (d is System.Windows.Media.GlyphRunDrawing run) yield return run;
            if (d is System.Windows.Media.DrawingGroup group)
                foreach (var glyph in group.Children.SelectMany(Glyphs)) yield return glyph;
        }
        var faces = Glyphs(drawing)
            .SelectMany(g => g.GlyphRun.GlyphTypeface.FamilyNames.Values).Distinct().ToList();
        Console.WriteLine("Rendered fonts: " + string.Join(", ", faces));
        Check(faces.Contains("PT Sans") && faces.Contains("Microsoft YaHei"), "native Latin and Chinese glyphs");
        win.ApplySettings(4, .3, .4, false, true, true, 16, "Segoe UI", "normal",
            4, palette, false, "#44101010", 1);
        Check(System.Windows.Documents.TextElement.GetFontFamily(list).Source == "Segoe UI", "custom font restored");
        win.ClearMessages();
        win.UpdateTranslation(raw);
        Check(list.Items.Count == 0, "late result ignored");
        win.Close();
        PlayerRoleTests();
        SpawnTransition();
    }

    static void PlayerRoleTests()
    {
        var overlap = PlayerColors.Parse("#123456 .*\nsquad ^(Pilot|Wing)$\nself:#AABBCC ^Pilot$\nself ^P.*\n#567890 .*");
        Check(overlap.Match("PILOT") == new PlayerStyle(PlayerRole.Self, "#AABBCC") &&
              overlap.Match("wing").Role == PlayerRole.Squadmate && overlap.Match("Other").Override == "#123456",
              "self beats squad, squad beats custom, first matching rule within each role wins");
        var styles = PlayerColors.Parse("self ^Pilot$\nsquad ^Wing$\nsquad:#AABBCC ^Mate$\n#0FFF0E ^Custom$");
        Check(styles.Match("CUSTOM").Role == PlayerRole.Custom && styles.Match("pilot").Override == null &&
              styles.Match("wing").Role == PlayerRole.Squadmate && styles.Match("") == null, "role parsing, no role inferred by color");
        var style = new PlayerStyle(PlayerRole.Self, "#123ABC");
        Check(PlayerColors.Parse(PlayerColors.Format(style, "^Test Pilot$")).Match("Test Pilot") == style,
            "role color override round trips");
        var win = new FloatWindow { Left = -16000, Top = -16000, PlayerStyleFor = styles.Match };
        var palette = new FloatPalette();
        var self = new ChatMessage { Sender="Pilot", Msg="push", Mode="Team" };
        var squad = new ChatMessage { Sender="Wing", Msg="hold", Mode="Team", Radio=true };
        var mate = new ChatMessage { Sender="Mate", Msg="help [B2]", Mode="所有人" };
        var rows = (ItemsControl)win.FindName("MessageList");
        FloatMessageItem Row(int i) => (FloatMessageItem)rows.Items[i];
        void Render()
        {
            win.ApplySettings(4, .3, .4, true, true, true, 16, "Segoe UI", "normal",
                4, palette, true, "#44000000", 1, .47);
            win.UpdateMessages(new[] { self, squad, mate });
        }
        Render();
        Check(Row(0).PlayerBrush.ToString()=="#FFD4A017" && Row(0).Segments[0].Brush==Row(0).PlayerBrush &&
              Row(0).Segments.Last().Brush.ToString()=="#FF95B7FF", "self team text uses light blue with gold ID");
        Check(Row(1).PlayerBrush.ToString()=="#FF0FFF0E" && Row(1).Segments.All(x=>x.Brush==Row(1).PlayerBrush),
            "squad radio uses nickname green");
        Check(Row(2).Segments.Take(3).All(s => s.Brush.ToString() == "#FF0FFF0E") &&
              Row(2).Segments.Last().Brush.ToString() == "#FF969650",
              "legacy squad override follows unified squad color on all-chat, except coordinates");
        win.UpdateMessages(new[] {
            new ChatMessage { Sender="Pilot", Mode="小队", Msg="111" },
            new ChatMessage { Sender="Ally", Mode="友军", Msg="注意该坐标位置！ [f4]", Radio=true },
            new ChatMessage { Sender="Wing", Mode="友军", Msg="注意战术地图！ [b2]", Radio=true }
        });
        Check(Row(0).Line == "[小队] Pilot: 111" &&
              Row(0).Segments.Select(s => s.Brush.ToString()).SequenceEqual(new[] { "#FFD4A017", "#FFD4A017", "#FF0FFF0E" }),
              "self squad typing keeps the gold tag and nickname with a green body");
        Check(Row(1).Segments[^2].Brush.ToString() == "#FF527AFF" && Row(2).Segments[^2].Brush.ToString() == "#FF0FFF0E" &&
              Row(1).Segments.Last().Brush.ToString() == "#FF969650" && Row(2).Segments.Last().Brush.ToString() == "#FF969650",
              "ordinary ally and squadmate coordinates use the same olive color regardless of body color");
        palette.SystemBrush=System.Windows.Media.Brushes.Orange;
        palette.AllyBrush=System.Windows.Media.Brushes.Aqua;
        self.Radio=true;
        squad.Radio=false;
        Render();
        Check(Row(0).PlayerBrush==palette.SystemBrush && Row(0).Segments.Last().Brush==palette.AllyBrush,
            "self team radio follows ally palette without re-saving");
        palette.SquadBrush = Brushes.Orchid;
        palette.CoordBrush = Brushes.Yellow;
        self.Mode = " 小\t队 ";
        self.Time = 36;
        self.Msg = "push [B2] then [C3]";
        squad.Mode = "Squad";
        Render();
        Check(Row(0).Segments[0].Brush.ToString() == "#FFC0C0C0" &&
              Row(0).Segments[1].Text == "[小队] " && Row(0).Segments[1].Brush == palette.SystemBrush &&
              Row(0).Segments[2].Brush == palette.SystemBrush && Row(0).Segments[3].Brush == palette.SquadBrush &&
              Row(0).Segments.Last().Brush == palette.CoordBrush, "self squad radio keeps own tag and ID, independent coordinates");
        Check(Row(1).Segments.All(s => s.Brush == palette.SquadBrush) &&
              Row(2).Segments.Take(3).All(s => s.Brush == palette.SquadBrush),
              "squad palette updates registered players across channels");
        win.HideNow();
        squad.TranslatedMessage="等一下";
        self.TranslatedMessage="推进 [B2] 再到 ［C3］";
        win.UpdateTranslation(squad);
        win.UpdateTranslation(self);
        Check(Row(1).Segments.Last().Brush == palette.SquadBrush && Row(1).OriginalBrush == palette.SquadBrush &&
              Row(0).Segments[1].Brush == palette.SystemBrush && Row(0).Segments[2].Brush == palette.SystemBrush &&
              Row(0).OriginalBrush == palette.SquadBrush, "role colors preserved on translation and original");
        var expected = new[] { palette.SquadBrush, palette.CoordBrush, palette.SquadBrush, palette.CoordBrush };
        Check(Row(0).Segments.Skip(3).Select(s => s.Brush).SequenceEqual(expected) &&
              Row(0).OriginalSegments.Select(s => s.Brush).SequenceEqual(expected) &&
              string.Concat(Row(0).OriginalSegments.Select(s => s.Text)) == self.Msg,
              "both translated and original coordinates keep their own color, including full-width brackets");
        SquadChannels(win, palette, Row);
        SelfChannels(win, Row);
        win.Close();
    }

    static void SquadChannels(FloatWindow win, FloatPalette palette, Func<int, FloatMessageItem> row)
    {
        var styles = PlayerColors.Parse("#123456 ^Custom$\nself:#90ABCD ^Pilot$");
        win.PlayerStyleFor = styles.Match;
        var cases = new[] {
            new ChatMessage { Sender="Guest", Mode="sQuAd", Msg="left flank" },
            new ChatMessage { Sender="Guest", Mode="友军", Msg="left flank" },
            new ChatMessage { Sender="Custom", Mode="小队", Msg="left flank" },
            new ChatMessage { Sender="Custom", Mode="所有人", Msg="left flank" },
            new ChatMessage { Sender="Pilot", Mode="Squad", Msg="left flank" },
            new ChatMessage { Sender="Pilot", Mode="所有人", Msg="left flank" }
        };
        win.UpdateMessages(cases);
        Check(row(0).Segments.All(s => s.Brush == palette.SquadBrush) &&
              row(1).Segments.Take(2).All(s => s.Brush == palette.AllyBrush) &&
              row(1).Segments.Last().Brush.ToString() == "#FFC0C0C0" && styles.Match("Guest") == null,
              "unregistered squad speaker does not become a teammate in later messages");
        Check(row(2).Segments.All(s => s.Brush == palette.SquadBrush) &&
              row(3).Segments.Take(2).All(s => s.Brush.ToString() == "#FF123456") &&
              row(3).Segments.Last().Brush.ToString() == "#FFC0C0C0",
              "squad channel overrides custom nickname color only for that message");
        Check(row(4).Segments.Take(2).All(s => s.Brush.ToString() == "#FF90ABCD") &&
              row(4).Segments.Last().Brush == palette.SquadBrush &&
              row(5).Segments.Take(2).All(s => s.Brush.ToString() == "#FF90ABCD") &&
              row(5).Segments.Last().Brush.ToString() == "#FFC0C0C0", "custom self color applies to both squad and all-chat prefixes");
        win.ApplySettings(4, .3, .4, true, false, true, 16, "Segoe UI", "normal",
            4, palette, true, "#44000000", 1);
        win.UpdateMessages(cases);
        Check(row(4).Line == "Pilot: left flank" && row(4).Segments.First().Brush.ToString() == "#FF90ABCD" &&
              row(4).Segments.Last().Brush == palette.SquadBrush &&
              row(0).Segments.All(s => s.Brush == palette.SquadBrush),
              "hiding the channel tag does not disable squad colors");
        palette.SquadBrush = new SolidColorBrush(Color.FromArgb(88, 20, 100, 7));
        cases[0].TranslatedMessage = "左翼";
        foreach (double? opacity in new double?[] { .35, null })
        {
            win.ApplySettings(4, .3, .4, true, true, true, 16, "Segoe UI", "normal",
                4, palette, true, "#44000000", 1, opacity);
            win.UpdateMessages(cases);
            var alpha = opacity.HasValue ? 255 : 88;
            Check(row(0).TextOpacity == (opacity ?? 1) &&
                  row(0).Segments.Concat(row(0).OriginalSegments).All(s => ((SolidColorBrush)s.Brush).Color.A == alpha) &&
                  ((SolidColorBrush)row(0).OutlineColor).Color.A == 68,
                  "squad text alpha independent of outline " + (opacity?.ToString() ?? "restore"));
        }
    }

    static void SelfChannels(FloatWindow win, Func<int, FloatMessageItem> row)
    {
        win.PlayerStyleFor = PlayerColors.Parse("self:#AABBCC ^Pilot$").Match;
        var palette = new FloatPalette {
            AllyBrush = Brushes.Aqua, NeutralBrush = Brushes.Coral, SquadBrush = Brushes.Orchid,
            SystemBrush = Brushes.Orange, CoordBrush = Brushes.Yellow, SelfTeamBrush = Brushes.SkyBlue
        };
        // Explicit radio flag and ordinary typing must use different body colors on the same channel.
        var channels = new[] {
            ("友\t军", "#FFAABBCC", palette.SelfTeamBrush, palette.AllyBrush),
            ("Team", "#FFAABBCC", palette.SelfTeamBrush, palette.AllyBrush),
            ("所\t有\t人", "#FFAABBCC", palette.NeutralBrush, palette.NeutralBrush),
            ("小队", "#FFAABBCC", palette.SquadBrush, palette.SquadBrush),
            ("All", "#FFAABBCC", palette.NeutralBrush, palette.NeutralBrush),
            ("Unknown", "#FFAABBCC", palette.AllyBrush, palette.AllyBrush)
        };
        foreach (bool showTag in new[] { true, false })
        foreach (bool radio in new[] { true, false })
        {
            win.ApplySettings(4, .3, .4, true, showTag, true, 16, "Segoe UI", "normal",
                4, palette, false, "#44000000", 1);
            var messages = channels.Select(c => new ChatMessage {
                Sender = "Pilot", Mode = c.Item1, Radio = radio, Msg = "watch left [D5]"
            }).ToArray();
            win.UpdateMessages(messages);
            win.HideNow();
            for (int i = 0; i < messages.Length; i++)
            {
                var (mode, name, typedBody, radioBody) = channels[i];
                var body = radio ? radioBody : typedBody;
                var item = row(i);
                bool Fits() => item.Segments.Count == (showTag ? 4 : 3) &&
                    item.Segments.Take(showTag ? 2 : 1).All(s => s.Brush.ToString() == name) &&
                    item.Segments[^2].Brush == body && item.Segments[^1].Brush == palette.CoordBrush;
                bool before = Fits() && item.Line.EndsWith(messages[i].Msg);
                messages[i].TranslatedMessage = "注意左侧 [D5]";
                win.UpdateTranslation(messages[i]);
                Check(before && Fits() && item.Line.EndsWith(messages[i].TranslatedMessage) &&
                      item.OriginalVisibility == Visibility.Visible && item.OriginalSegments[0].Brush == body &&
                      item.OriginalSegments[1].Brush == palette.CoordBrush,
                      $"self {mode.Trim()} source and translation, radio={radio}, tag={showTag}");
            }
        }

        var examples = new[] {
            new ChatMessage { Sender="Pilot", Mode="Team", Msg="Cover me! [C3]", TranslatedMessage="请保护我 [C3]" },
            new ChatMessage { Sender="Pilot", Mode="友军", Msg="空袭警报！" },
            new ChatMessage { Sender="Pilot", Mode="友军", Msg="guard my six [C3]", TranslatedMessage="掩护我！ [C3]" },
            new ChatMessage { Sender="Other", Mode="友军", Msg="guard my six [C3]" }
        };
        win.UpdateMessages(examples);
        Check(row(0).Segments[^2].Brush == palette.AllyBrush && row(0).OriginalSegments[0].Brush == palette.AllyBrush &&
              row(1).Segments.Last().Brush == palette.AllyBrush && row(2).Segments[^2].Brush == palette.SelfTeamBrush &&
              row(2).OriginalSegments[0].Brush == palette.SelfTeamBrush && row(3).Segments[^2].Brush == palette.NeutralBrush,
              "unflagged radio uses original wording only, self team color never leaks to other players");

        palette.SelfTeamBrush = new SolidColorBrush(Color.FromArgb(71, 90, 140, 171));
        foreach (double? opacity in new double?[] { .4, null })
        {
            win.ApplySettings(4, .3, .4, true, true, true, 16, "Segoe UI", "normal",
                4, palette, false, "#44000000", 1, opacity);
            win.UpdateMessages(examples);
            Check(((SolidColorBrush)row(2).Segments[^2].Brush).Color.A == (opacity.HasValue ? 255 : 71) &&
                  row(2).OriginalSegments[0].Brush == row(2).Segments[^2].Brush &&
                  row(2).OriginalSegments[1].Brush == palette.CoordBrush && row(0).Segments[^2].Brush == palette.AllyBrush,
                  "self team text alpha and coordinate palette " + (opacity?.ToString() ?? "restore"));
        }
    }

    static void SpawnTransition()
    {
        var window = new FloatWindow { Left = -16000, Top = -16000 };
        var poller = new ChatPoller();
        poller.SpawnGateChanged += window.SetSpawnHidden;
        poller.MessagesReceived += window.UpdateMessages;
        var tick = typeof(ChatPoller).GetMethod("TickAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        void Poll() => ((Task)tick.Invoke(poller, null)).GetAwaiter().GetResult();
        ChatService.Spawned = SpawnMarker.Read("[]");
        Poll();
        Poll();
        ChatService.Count = 1;
        Poll();
        Check(!window.IsVisible && poller.SpawnGateHidden, "selection suppresses auto popup");
        window.SetHoldVisible(true);
        Check(window.IsVisible, "Alt peek during selection");
        window.SetHoldVisible(false);
        ChatService.Spawned = SpawnMarker.Read(@"[{""icon"":""Player"",""color"":""#faC81E"",""blink"":0}]");
        ChatService.Count++;
        Poll();
        Poll();
        Check(window.IsVisible, "new chat on spawn tick opens overlay");
        window.HideNow();
        Poll();
        Check(!window.IsVisible, "same chat does not reopen overlay");
        const string blink = @"[{""type"":""ground_model"",""icon"":""Player"",""color"":""#043FFF"",""blink"":2}]";
        ChatService.Spawned = SpawnMarker.Read(blink);
        for (int i = 0; i < 4; i++)
        {
            ChatService.Count++;
            Poll();
            Poll();
            Check(window.IsVisible && !poller.SpawnGateHidden, $"radio blink keeps popup {i+1}");
            window.HideNow();
        }
        ChatService.Spawned = SpawnMarker.Read(@"[{""icon"":""Player"",""color"":""#174DFF"",""blink"":0}]");
        Poll();
        Poll();
        Check(poller.SpawnGateHidden, "spectating still hides");
        ChatService.Spawned = SpawnMarker.Read(blink);
        ChatService.Count++;
        Poll();
        Poll();
        Check(poller.SpawnGateHidden && !window.IsVisible, "spectator blink stays hidden");
        window.Close();
    }

    static async Task FallbackTests()
    {
        long clock = 100;
        var route = new ModelFallback(3, () => clock);
        var visits = new System.Collections.Generic.List<int>();
        Task<string> Send(int i)
        {
            visits.Add(i);
            return i switch
            {
                0 => throw new TimeoutException(),
                1 => Task.FromException<string>(new System.Net.Http.HttpRequestException()),
                _ => Task.FromResult("第三个模型")
            };
        }
        Check(await route.RunAsync(Send) == "第三个模型" && visits.SequenceEqual(new[] {0,1,2}), "fallback order");
        visits.Clear();
        clock += 29999;
        await route.RunAsync(Send);
        Check(visits.SequenceEqual(new[] {2}), "skip cooling models");
        clock++;
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = route.RunAsync(i => i == 0 ? gate.Task : Task.FromResult(i));
        Check(await route.RunAsync(i => Task.FromResult(i)) == 1, "one recovery probe per model");
        gate.SetResult(0);
        Check(await probe == 0 && await route.RunAsync(i => Task.FromResult(i)) == 0, "automatic failback");
        var broken = new ModelFallback(2, () => clock);
        int calls = 0;
        var live = new LiveTranslations(text => broken.RunAsync<string>(i =>
        {
            calls++;
            throw new TimeoutException();
        }));
        var msg = new ChatMessage { Id=8, Msg="help!" };
        Check(await live.Request(msg,"zh-CN") == msg.Msg && calls == 2, "all failed, no second pass");
        Check(await live.Request(new ChatMessage { Id=9, Msg="help!" },"zh-CN") == msg.Msg && calls == 2, "all cooling");
        Check(await broken.RunAsync(i => Task.FromResult(i), probe:true) == 0, "manual retry during cooldown");
    }

    static async Task Pipeline()
    {
        foreach (var s in new[] {"收到！","A点集合","[B2]","666","！？","😂"})
            Check(!LiveTranslations.NeedsTranslation(s, "zh-CN"), "passthrough " + s);
        foreach (var s in new[] {"B2 tank","别去 A, two rats","攻撃して","помоги","RTB","Cover me!"})
            Check(LiveTranslations.NeedsTranslation(s, "zh-CN"), "translate " + s);
        Check(LiveTranslations.NeedsTranslation("掩护我","en"), "foreign target preserved");
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls=0;
        var live = new LiveTranslations(s =>
        {
            Interlocked.Increment(ref calls);
            return s == "slow" ? gate.Task : Task.FromResult("快");
        });
        var first = new ChatMessage { Id=1, Msg="slow" };
        var slow = live.Request(first, "zh-CN");
        Check(ReferenceEquals(slow,live.Request(first,"zh-CN")), "shared in-flight request");
        var fast = live.Request(new ChatMessage { Id=2, Msg="fast" }, "zh-CN");
        Check(await fast.WaitAsync(TimeSpan.FromSeconds(2)) == "快" && !slow.IsCompleted, "no batch wait");
        gate.SetResult("慢");
        Check(await slow == "慢" && calls==2, "slow reply");
        Check(await live.Request(new ChatMessage {Id=3, Msg="收到"},"zh-CN")=="收到" && calls==2,"zero model calls for passthrough");
        live.Reset();
        Check(!ReferenceEquals(slow,live.Request(first,"zh-CN")),"session reset");
        int attempts=0;
        var retry = new LiveTranslations(s => ++attempts==1 ? throw new TimeoutException() : Task.FromResult("重试成功"));
        Check(await retry.Request(first,"zh-CN")=="重试成功" && attempts==2,"retry after failure");
        int failures = 0;
        var offline = new LiveTranslations(s => { failures++; throw new TimeoutException(); });
        Check(await offline.Request(first,"zh-CN") == first.Msg &&
              await offline.Request(first,"zh-CN") == first.Msg && failures == 2, "offline keeps source, retry bounded");
        var old = new LiveTranslations(s => Task.FromResult("译文"));
        var one = old.Request(first,"zh-CN");
        Check(!ReferenceEquals(one,old.Request(new ChatMessage { Id=1, Msg="different" },"zh-CN")), "reused id distinct text");
        Check(!ReferenceEquals(one,old.Request(first,"en")), "language switch");

    }
}
