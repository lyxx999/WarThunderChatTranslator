using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Entities;
using WarThunderChatTranslator.Helpers;

namespace WarThunderChatTranslator.FloatWindow
{
    /// <summary>
    /// 浮窗协调器：管理启用状态（持久化）、内置轮询器、游戏前台侦测，
    /// 并把消息推进 WPF 浮窗。
    /// WPF 浮窗运行在专用 STA 线程上（自带消息泵），所有窗口操作经
    /// WPF Dispatcher 切到该线程执行，不依赖 WinUI 主线程的调度 API。
    /// </summary>
    public sealed class FloatWindowController
    {
        public static FloatWindowController Instance { get; private set; }

        private Thread _uiThread;
        private Dispatcher _uiDispatcher;
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);

        private FloatWindow _window;
        private ChatPoller _poller;
        private GameFocusWatcher _focusWatcher;
        private EnterHoldWatcher _enterWatcher;
        private AltHoldWatcher _altWatcher;
        private IReadOnlyList<ChatMessage> _latest;
        private volatile bool _enabled;
        private volatile bool _disposed;

        // 设置快照（LoadSettings 刷新，在 WPF 线程应用）
        private double _displayDuration = 3;
        private double _fadeSpeed = 0.5;
        private double _opacity = 0.20;
        private bool _showOriginal;
        private bool _showChannelTag = true;
        private bool _pinned;
        private bool _outlineEnabled;
        private string _outlineColor = "#FFFFFFFF";
        private double _outlineWidth = 1;
        private double _lineSpacing; // 行间距（加在字号之上，仅计一次）
        private string _clearMode = "exit"; // "exit"=退出对局立即清空，"next"=下一局开始时清空
        private bool _enterTogglePin = true; // 长按回车切换浮窗固定显示（仅游戏前台时生效）
        private int _enterHoldMs = EnterHoldWatcher.DefaultHoldThresholdMs; // 长按回车判定阈值
        private bool _showOnAltHold = true; // 对局中按住 Alt 临时显示浮窗
        private bool _perVehicleLayout = true; // 按载具类型分别记忆浮窗位置与大小
        private bool _layoutPerVehicle = true; // 当前窗口实际按哪种规则摆放（用于识别开关变化）
        private string _vehicleKind; // 对局中所开载具类型：air / tank / naval（null=未定或不在对局）
        private bool _hideWhenGameInactive; // 游戏（且翻译器自己）都不在前台时隐藏浮窗
        private bool _hideOnSpawnScreen = true; // 还在选车/重生界面（没出生）时隐藏浮窗
        private double _pollIntervalSec = ChatPoller.DefaultIntervalSeconds; // 向游戏问一次"有新消息吗"的间隔

        public bool Enabled => _enabled;
        public event Action<bool> EnabledChanged;

        /// <summary>
        /// 在 App.OnLaunched 调用。启动 WPF 浮窗线程。
        /// 环境变量 WCT_FLOAT_ON=1 可强制启用（开发测试用）。
        /// </summary>
        public void Init()
        {
            Instance = this;

            _enabled = Environment.GetEnvironmentVariable("WCT_FLOAT_ON") == "1"
                || ParseBool(ApplicationConfig.GetSettings("FloatWindow_Enabled"));

            LoadSettings();

            _uiThread = new Thread(RunWpf) { IsBackground = true, Name = "WctFloatWindow" };
            _uiThread.SetApartmentState(ApartmentState.STA);
            _uiThread.Start();

            // 等浮窗线程就绪（创建 WPF Application 需要一点时间）；
            // 超时不致命——后续 BeginUi 会继续等待 IsSet
            _ready.Wait(TimeSpan.FromSeconds(5));
        }

        public void SetEnabled(bool on)
        {
            if (_disposed || _enabled == on)
            {
                return;
            }

            _enabled = on;
            ApplicationConfig.SaveSettings("FloatWindow_Enabled", on ? "true" : "false");
            EnabledChanged?.Invoke(on);

            BeginUi(() =>
            {
                if (_disposed)
                {
                    return;
                }

                if (on)
                {
                    LoadSettings();
                    StartFloat();
                }
                else
                {
                    _poller?.Stop();
                    _enterWatcher?.Stop();
                    _altWatcher?.Stop();
                    _window?.HideNow();
                }
            });
        }

        /// <summary>设置页改动后调用：刷新设置快照并应用到浮窗。</summary>
        public void ApplySettings()
        {
            if (_disposed || !_enabled)
            {
                return;
            }

            LoadSettings();

            BeginUi(() =>
            {
                if (_window == null)
                {
                    return;
                }

                ApplyAppearance();
                if (_poller != null)
                {
                    // 轮询间隔改了就换节奏：不重建轮询器，避免把旧消息当成新消息重报一遍
                    _poller.IntervalSeconds = _pollIntervalSec;
                }
                SyncEnterWatcher();
                SyncAltWatcher();
                if (_perVehicleLayout != _layoutPerVehicle)
                {
                    // 刚切换「按载具类型分别记忆」：立刻把窗口挪到对应的那一份位置
                    _layoutPerVehicle = _perVehicleLayout;
                    ApplyVehicleLayout();
                }
                ApplyFocusGate();
                ApplySpawnGate();
                // 重渲染现有消息，使描边/颜色等外观改动立即生效（不使隐藏窗口出现）
                if (_pinned || _window.IsVisible)
                {
                    _window.UpdateMessages(_latest ?? new List<ChatMessage>());
                }
            });
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try
            {
                _poller?.Stop();
            }
            catch
            {
                // 忽略：进程正在退出
            }
            try
            {
                _focusWatcher?.Stop();
            }
            catch
            {
                // 忽略：进程正在退出
            }
            try
            {
                _enterWatcher?.Stop();
            }
            catch
            {
                // 忽略：进程正在退出
            }
            try
            {
                _altWatcher?.Stop();
            }
            catch
            {
                // 忽略：进程正在退出
            }
            try
            {
                if (_ready.IsSet && _uiDispatcher != null && !_uiDispatcher.HasShutdownStarted)
                {
                    _uiDispatcher.Invoke(() =>
                    {
                        _window?.Close();
                        _window = null;
                    });
                    _uiDispatcher.InvokeShutdown();
                }
            }
            catch
            {
                // 忽略：进程正在退出
            }
            Instance = null;
        }

        // ---------- WPF 浮窗线程 ----------

        private void RunWpf()
        {
            try
            {
                _uiDispatcher = Dispatcher.CurrentDispatcher;

                if (System.Windows.Application.Current == null)
                {
                    var wpfApp = new System.Windows.Application();
                    wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                }

                _focusWatcher = new GameFocusWatcher();
                _focusWatcher.GameForegroundChanged += OnGameForegroundChanged;
                _focusWatcher.SelfForegroundChanged += OnSelfForegroundChanged;
                _focusWatcher.Start();

                if (_enabled)
                {
                    StartFloat();
                }

                _ready.Set();
                Dispatcher.Run();
            }
            catch
            {
                // 浮窗线程崩溃不影响主程序：放行等待者后退出
                _ready.Set();
            }
        }

        // ---------- 以下方法都在 WPF 浮窗线程执行 ----------

        private void StartFloat()
        {
            EnsureWindow();
            if (_poller == null)
            {
                _poller = new ChatPoller();
                _poller.MessagesReceived += OnMessagesReceived;
                _poller.MatchStarted += OnMatchStarted;
                _poller.MatchEnded += OnMatchEnded;
                _poller.VehicleKindChanged += OnVehicleKindChanged;
                _poller.SpawnGateChanged += OnSpawnGateChanged;
            }
            _poller.IntervalSeconds = _pollIntervalSec;
            _poller.Start();
            SyncEnterWatcher();
            SyncAltWatcher();
            if (_pinned)
            {
                // 固定模式：即使暂无消息也立即显示（占位提示）
                _window.UpdateMessages(_latest ?? new List<ChatMessage>());
            }
        }

        private void EnsureWindow()
        {
            if (_window != null)
            {
                return;
            }

            _window = new FloatWindow();
            _window.LayoutChanged += OnLayoutChanged;

            ReadRect(_perVehicleLayout ? _vehicleKind : null,
                out double? left, out double? top, out double? width, out double? height);
            _layoutPerVehicle = _perVehicleLayout;
            _window.RestoreLayout(left, top, width, height);
            ApplyAppearance();

            // 初始穿透状态：游戏在前台则立即穿透
            _window.SetClickThrough(GameFocusWatcher.IsGameInForeground());
            ApplyFocusGate();
            ApplySpawnGate();
        }

        public void ResetCurrentLayout()
        {
            BeginUi(() =>
            {
                if (_disposed) return;
                if (_window == null)
                {
                    ApplicationConfig.SaveSettings("FloatWindow_Position", "");
                    ApplicationConfig.SaveSettings("FloatWindow_Size", "");
                    return;
                }
                _window.RestoreLayout(null, null, 340, 220);
                OnLayoutChanged(_window.Left, _window.Top, _window.Width, _window.Height);
            });
        }

        private void OnLayoutChanged(double left, double top, double width, double height)
        {
            string pos = string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##}", left, top);
            string size = string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##}", width, height);
            ApplicationConfig.SaveSettings("FloatWindow_Position", pos);
            ApplicationConfig.SaveSettings("FloatWindow_Size", size);
            // 全局那一份始终跟着最新拖动结果走：关掉「按载具类型分别记忆」时窗口就停在这儿
            if (_perVehicleLayout && !string.IsNullOrEmpty(_vehicleKind))
            {
                ApplicationConfig.SaveSettings("FloatWindow_Position_" + _vehicleKind, pos);
                ApplicationConfig.SaveSettings("FloatWindow_Size_" + _vehicleKind, size);
            }
        }

        /// <summary>读某载具类型记住的位置/大小；该类型没单独拖动过就回落到全局那一份。</summary>
        private static void ReadRect(string kind, out double? left, out double? top,
            out double? width, out double? height)
        {
            string suffix = string.IsNullOrEmpty(kind) ? string.Empty : "_" + kind;
            ReadPair("FloatWindow_Position" + suffix, out left, out top);
            ReadPair("FloatWindow_Size" + suffix, out width, out height);
            if (suffix.Length == 0)
            {
                return;
            }
            if (!left.HasValue || !top.HasValue)
            {
                ReadPair("FloatWindow_Position", out left, out top);
            }
            if (!width.HasValue || !height.HasValue)
            {
                ReadPair("FloatWindow_Size", out width, out height);
            }
        }

        private static void ReadPair(string key, out double? first, out double? second)
        {
            first = null;
            second = null;
            var raw = ApplicationConfig.GetSettings(key);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }
            var parts = raw.Split(',');
            if (parts.Length == 2
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
            {
                first = x;
                second = y;
            }
        }

        private void OnMessagesReceived(IReadOnlyList<ChatMessage> messages)
        {
            if (_disposed || !_enabled)
            {
                return;
            }

            BeginUi(() =>
            {
                if (_disposed || !_enabled)
                {
                    return;
                }
                // Only schedule rows the overlay can show. Keep game order, prioritize newest work.
                _latest = messages;
                EnsureWindow();
                var pending = new List<(ChatMessage Row, Task<string> Result)>();
                foreach (var row in messages.TakeLast(FloatWindow.MaxMessages).Reverse())
                {
                    if (row.TranslatedMessage != null) continue; // developer preview
                    var work = ChatService.Translate(row);
                    if (work.IsCompletedSuccessfully) row.TranslatedMessage = work.Result;
                    else pending.Add((row, work));
                }
                _window.UpdateMessages(messages);
                foreach (var item in pending) _ = UpdateRowAsync(messages, item.Row, item.Result);
            });
        }

        private async Task UpdateRowAsync(IReadOnlyList<ChatMessage> snapshot, ChatMessage row, Task<string> work)
        {
            var text = await work.ConfigureAwait(false);
            if (text == row.Msg) return;
            BeginUi(() =>
            {
                // A newer snapshot has its own observer of the shared task.
                if (_disposed || !_enabled || !ReferenceEquals(snapshot, _latest)) return;
                row.TranslatedMessage = text;
                _window?.UpdateTranslation(row);
            });
        }

        // ---------- 对局边界（轮询器线程触发） ----------

        private void OnMatchStarted()
        {
            if (_disposed || !_enabled)
            {
                return;
            }
            // 新局开始：消息 ID 可能重复，先清翻译缓存
            ChatService.ClearTranslationCache();
            if (_clearMode == "next")
            {
                BeginUi(() =>
                {
                    if (_disposed || !_enabled)
                    {
                        return;
                    }
                    _latest = null;
                    _window?.ClearMessages();
                });
            }
        }

        private void OnMatchEnded()
        {
            if (_disposed || !_enabled)
            {
                return;
            }
            ChatService.ClearTranslationCache();
            if (_clearMode == "exit")
            {
                BeginUi(() =>
                {
                    if (_disposed || !_enabled)
                    {
                        return;
                    }
                    _latest = null;
                    _window?.ClearMessages();
                });
            }
        }

        private void OnGameForegroundChanged(bool gameForeground)
        {
            if (_disposed)
            {
                return;
            }

            BeginUi(() =>
            {
                if (!_disposed)
                {
                    _window?.SetClickThrough(gameForeground);
                    ApplyFocusGate();
                }
            });
        }

        private void OnSelfForegroundChanged(bool selfForeground)
        {
            if (_disposed)
            {
                return;
            }

            BeginUi(() =>
            {
                if (!_disposed)
                {
                    ApplyFocusGate();
                }
            });
        }

        /// <summary>
        /// 「游戏不在前台时隐藏浮窗」：翻译器自己的界面在前台时视同在前台，
        /// 这样改设置能实时看到浮窗效果。解除隐藏后固定模式立即恢复显示，
        /// 普通模式等下一条消息再弹（不把失焦期间的旧消息推出来）。
        /// 在 WPF 线程调用。
        /// </summary>
        private void ApplyFocusGate()
        {
            if (_window == null)
            {
                return;
            }

            if (!_hideWhenGameInactive
                || GameFocusWatcher.IsGameInForeground()
                || GameFocusWatcher.IsSelfInForeground())
            {
                _window.SetForcedHidden(false);
                if (_pinned)
                {
                    _window.UpdateMessages(_latest ?? new List<ChatMessage>());
                }
            }
            else
            {
                _window.SetForcedHidden(true);
            }
        }

        // ---------- 选车/重生界面隐藏（WPF 线程） ----------

        /// <summary>
        /// 「选车界面隐藏浮窗」：还没出生（选车、阵亡等待重生、观战队友）时收起浮窗，
        /// 免得它压在选择界面上。这道门只在确认为对局中时才可能落下，车库与结算页不受影响。
        /// 按住 Alt 的查看不受这道门限制，松手后由 FloatWindow 自己收回。
        /// 在 WPF 线程调用。
        /// </summary>
        private void ApplySpawnGate()
        {
            if (_window == null)
            {
                return;
            }

            bool hide = _hideOnSpawnScreen && _poller != null && _poller.SpawnGateHidden;
            _window.SetSpawnHidden(hide);
            if (!hide && _pinned)
            {
                // 出生了：固定显示的浮窗立刻放回来（选车界面期间是被这道门收起的）
                _window.UpdateMessages(_latest ?? new List<ChatMessage>());
            }
        }

        private void OnSpawnGateChanged(bool hidden)
        {
            // 浮窗因"还没出生"被收起 / 出生后恢复：排查"浮窗不弹"时要能看到是哪一道门拦的
            NLog.LogManager.GetCurrentClassLogger().Info("float hidden by spawn-screen gate={0}", hidden);
            if (_disposed || !_enabled)
            {
                return;
            }

            BeginUi(() =>
            {
                if (!_disposed)
                {
                    ApplySpawnGate();
                }
            });
        }

        // ---------- 长按回车切换固定显示（WPF 线程） ----------

        /// <summary>按设置启停长按回车侦测（在 WPF 线程调用）。</summary>
        private void SyncEnterWatcher()
        {
            if (_enterTogglePin && _enabled)
            {
                if (_enterWatcher == null)
                {
                    _enterWatcher = new EnterHoldWatcher();
                    _enterWatcher.LongPressEnter += OnLongPressEnter;
                }
                _enterWatcher.HoldThresholdMs = _enterHoldMs;
                _enterWatcher.Start();
            }
            else
            {
                _enterWatcher?.Stop();
            }
        }

        private void OnLongPressEnter()
        {
            if (_disposed || !_enabled)
            {
                return;
            }

            BeginUi(() =>
            {
                if (_disposed || !_enabled || _window == null)
                {
                    return;
                }

                _pinned = !_pinned;
                ApplicationConfig.SaveSettings("FloatWindow_Pinned", _pinned ? "true" : "false");
                ApplyAppearance();
                // 开固定：立即显示（无消息时显示占位）；关固定：重启显示计时器到时淡出
                _window.UpdateMessages(_latest ?? new List<ChatMessage>());
            });
        }

        // ---------- 按住 Alt 临时显示（WPF 线程） ----------

        /// <summary>按设置启停 Alt 按住侦测（在 WPF 线程调用）。</summary>
        private void SyncAltWatcher()
        {
            if (_showOnAltHold && _enabled)
            {
                if (_altWatcher == null)
                {
                    _altWatcher = new AltHoldWatcher();
                    _altWatcher.HoldChanged += OnAltHoldChanged;
                }
                _altWatcher.Start();
            }
            else
            {
                _altWatcher?.Stop();
            }
        }

        private void OnAltHoldChanged(bool down)
        {
            NLog.LogManager.GetCurrentClassLogger().Info("alt peek edge down={0} enabled={1}", down, _enabled);
            if (_disposed || !_enabled)
            {
                return;
            }

            BeginUi(() =>
            {
                if (_disposed || !_enabled)
                {
                    return;
                }
                if (down)
                {
                    // 还没有任何消息可看时不凭空弹窗
                    if (_latest == null)
                    {
                        NLog.LogManager.GetCurrentClassLogger().Info("alt peek skipped: no messages received yet");
                        return;
                    }
                    EnsureWindow();
                    _window.SetHoldVisible(true);
                    _window.UpdateMessages(_latest);
                }
                else
                {
                    _window?.SetHoldVisible(false);
                }
            });
        }

        // ---------- 按载具类型分别记忆位置（WPF 线程） ----------

        private void OnVehicleKindChanged(string kind)
        {
            if (_disposed || !_enabled)
            {
                return;
            }

            BeginUi(() =>
            {
                if (_disposed || !_enabled)
                {
                    return;
                }
                _vehicleKind = kind;
                if (string.IsNullOrEmpty(kind) || !_perVehicleLayout || _window == null)
                {
                    return; // 不在对局/没开分别记忆：保持原位，不做任何挪动
                }
                ApplyVehicleLayout();
                // 位置会自己跳动，没有这行日志用户只会觉得"浮窗怎么跑这儿来了"
                NLog.LogManager.GetCurrentClassLogger().Info("float layout switched to vehicle kind '{0}'", kind);
            });
        }

        /// <summary>把窗口摆到当前载具类型记住的位置与大小（该类型没记过则沿用全局那份）。</summary>
        private void ApplyVehicleLayout()
        {
            if (_window == null)
            {
                return;
            }
            ReadRect(_perVehicleLayout ? _vehicleKind : null,
                out double? left, out double? top, out double? width, out double? height);
            _window.RestoreLayout(left, top, width, height);
        }

        /// <summary>把操作投递到 WPF 浮窗线程（线程安全）。</summary>
        private void BeginUi(Action action)
        {
            try
            {
                var dispatcher = _uiDispatcher;
                if (dispatcher != null && !_uiDispatcher.HasShutdownStarted)
                {
                    dispatcher.BeginInvoke(action);
                }
            }
            catch
            {
                // 线程已在关闭：丢弃
            }
        }

        private void LoadSettings()
        {
            _displayDuration = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_DisplayDuration"), 3);
            _fadeSpeed = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_FadeSpeed"), 0.5);
            _opacity = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_Opacity"), 40) / 100.0;
            _showOriginal = ParseBool(ApplicationConfig.GetSettings("FloatWindow_ShowOriginal"));
            // 频道标识（[友军]/[所有人] 前缀）默认开：与游戏内聊天一致
            _showChannelTag = ApplicationConfig.GetSettings("FloatWindow_ShowChannelTag") == null
                || ParseBool(ApplicationConfig.GetSettings("FloatWindow_ShowChannelTag"));
            _pinned = ParseBool(ApplicationConfig.GetSettings("FloatWindow_Pinned"));
            _outlineEnabled = ParseBool(ApplicationConfig.GetSettings("FloatWindow_Outline"));
            _outlineColor = ApplicationConfig.GetSettings("FloatWindow_OutlineColor") ?? "#FFFFFFFF";
            _outlineWidth = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_OutlineWidth"), 1);
            _lineSpacing = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_LineSpacing"), 4);
            _clearMode = ApplicationConfig.GetSettings("FloatWindow_ClearMode") ?? "exit";
            _enterTogglePin = ApplicationConfig.GetSettings("FloatWindow_TogglePinByEnter") == null
                || ParseBool(ApplicationConfig.GetSettings("FloatWindow_TogglePinByEnter"));
            _enterHoldMs = ParseInt(ApplicationConfig.GetSettings("FloatWindow_EnterHoldMs"),
                EnterHoldWatcher.DefaultHoldThresholdMs);
            _showOnAltHold = ApplicationConfig.GetSettings("FloatWindow_ShowOnAltHold") == null
                || ParseBool(ApplicationConfig.GetSettings("FloatWindow_ShowOnAltHold"));
            _perVehicleLayout = ApplicationConfig.GetSettings("FloatWindow_PerVehicleLayout") == null
                || ParseBool(ApplicationConfig.GetSettings("FloatWindow_PerVehicleLayout"));
            _hideWhenGameInactive = ParseBool(ApplicationConfig.GetSettings("FloatWindow_HideWhenGameInactive"));
            _hideOnSpawnScreen = ApplicationConfig.GetSettings("FloatWindow_HideOnSpawnScreen") == null
                || ParseBool(ApplicationConfig.GetSettings("FloatWindow_HideOnSpawnScreen"));
            _pollIntervalSec = ParseDouble(ApplicationConfig.GetSettings("FloatWindow_PollInterval"),
                ChatPoller.DefaultIntervalSeconds);
        }

        private void ApplyAppearance()
        {
            double fontSize = ParseDouble(ApplicationConfig.GetSettings("FontSize"), 16);
            if (fontSize <= 0)
            {
                fontSize = 16;
            }

            string fontName = ApplicationConfig.GetSettings("FontFamily") ?? FloatWindow.NativeFontName;
            string fontStyle = ApplicationConfig.GetSettings("FontStyle") ?? "normal";
            // 文字颜色统一来自「字体和样式」页
            _window.PlayerStyleFor = ChatService.StyleFor;
            _window.ApplySettings(
                _displayDuration,
                _fadeSpeed,
                _opacity,
                _showOriginal,
                _showChannelTag,
                _pinned,
                fontSize,
                fontName,
                fontStyle,
                _lineSpacing,
                new FloatPalette
                {
                    AllyBrush = ParseBrush(ApplicationConfig.GetSettings("AllyFontColor"), "#FF527AFF"),
                    SelfTeamBrush = ParseBrush(ApplicationConfig.GetSettings("SelfTeamFontColor"), PlayerStyle.SelfTeamDefault),
                    SquadBrush = ParseBrush(ApplicationConfig.GetSettings("SquadFontColor"), "#FF0FFF0E"),
                    EnemyBrush = ParseBrush(ApplicationConfig.GetSettings("EnemyFontColor"), "#FFF25A54"),
                    SystemBrush = ParseBrush(ApplicationConfig.GetSettings("SystemFontColor"), "#FFD4A017"),
                    NeutralBrush = ParseBrush(ApplicationConfig.GetSettings("NeutralFontColor"), "#FFC0C0C0"),
                    CoordBrush = ParseBrush(ApplicationConfig.GetSettings("CoordFontColor"), PlayerStyle.CoordDefault),
                },
                _outlineEnabled,
                _outlineColor,
                _outlineWidth,
                ApplicationConfig.UnifiedTextOpacity ? ApplicationConfig.TextOpacityPercent / 100.0 : null);
        }

        private static double ParseDouble(string value, double fallback)
        {
            // 注意：0 是合法值（背景不透明度可为 0），只拒绝负数与非法输入
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0)
            {
                return v;
            }
            return fallback;
        }

        private static bool ParseBool(string value)
        {
            return bool.TryParse(value, out bool b) && b;
        }

        private static int ParseInt(string value, int fallback)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0
                ? v
                : fallback;
        }

        private static Brush ParseBrush(string argb, string fallback)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(argb))
                {
                    return (Brush)new BrushConverter().ConvertFromString(argb);
                }
            }
            catch
            {
                // 非法颜色：用默认
            }
            return (Brush)new BrushConverter().ConvertFromString(fallback);
        }
    }
}
