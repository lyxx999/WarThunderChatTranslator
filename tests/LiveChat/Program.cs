using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        var colors = PlayerColors.Parse("#ffa120 ^Ace_77$\r#00ff00 ^ace_.*\n#eeeeee ^北风$");
        Check(colors.Match("ace_77") == "#ffa120" && colors.Match("ACE_2") == "#00ff00" &&
              colors.Match("北风") == "#eeeeee" && colors.Match("Other") == null, "regex priority");
        foreach (var invalid in new[] { "#NONSEN ^Jack$", "#ffffff (unclosed" })
        {
            try { PlayerColors.Parse(invalid); throw new Exception("Invalid rule accepted"); }
            catch (FormatException) { Check(true, "invalid rule rejected"); }
        }

        var win = new FloatWindow { Left = -16000, Top = -16000, PlayerColor = colors.Match };
        win.ApplySettings(4, .3, .2, true, true, true, 15, "Segoe UI", "normal",
            0, new FloatPalette(), true, "#FF101010", 1);
        var raw = new ChatMessage { Id=1, Sender="Ace_77", Mode="Team", Msg="cover me [B2]" };
        var other = new ChatMessage { Id=2, Sender="Other", Msg="收到" };
        win.UpdateMessages(new[] {raw, other});
        win.UpdateLayout();
        var list = (ItemsControl)win.FindName("MessageList");
        var item = (FloatMessageItem)list.Items[0];
        Check(item.Line.Contains(raw.Msg) && item.OriginalVisibility == Visibility.Collapsed, "immediate source, no duplicate");
        Check(item.Segments.Single(s => s.Text.Contains("Ace_77")).Brush.ToString() == "#FFFFA120" &&
              item.Segments[0].Brush.ToString() != "#FFFFA120", "name color only");
        var second = list.Items[1];
        raw.TranslatedMessage = "掩护我 [B2]";
        win.UpdateTranslation(raw);
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_,_) => {timer.Stop(); frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
        Check(item.Line.Contains(raw.TranslatedMessage) && item.OriginalVisibility == Visibility.Visible &&
              item.OriginalLine == raw.Msg, "row updated after fade, original retained");
        Check(ReferenceEquals(second, list.Items[1]), "other row unchanged");
        win.ClearMessages();
        win.UpdateTranslation(raw);
        Check(list.Items.Count == 0, "late result ignored");
        win.Close();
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
