using Microsoft.UI.Xaml;
using System;
using System.IO;
using WarThunderChatTranslator.Configurations;
using System.Threading.Tasks;
using Application = Microsoft.UI.Xaml.Application;
using H.NotifyIcon;
using Microsoft.UI;
using System.Collections.Generic;
using Windows.UI.Notifications;
using Windows.ApplicationModel.Core;
using NLog;
using WarThunderChatTranslator.Helpers;
using WarThunderChatTranslator.FloatWindow;
using Microsoft.UI.Xaml.Input;
using WinUICommunity;
using System.Threading; // 引入命名空间

namespace WarThunderChatTranslator
{
    public partial class App : Microsoft.UI.Xaml.Application
    {
        public NLog.Logger logger;
        public static IThemeService themeService { get; set; }

        private Window m_window;
        internal IntPtr SettingsHandle => WinRT.Interop.WindowNative.GetWindowHandle(m_window);
        public TaskbarIcon TrayIcon { get; private set; }
        private FloatWindowController _floatController;

        private static Mutex mutex; // 定义静态 Mutex 变量

        public App()
        {
            // 创建 Mutex，判断是否已经存在同名 Mutex
            bool isNewInstance;
            mutex = new Mutex(true, "WarThunderChatTranslator_Mutex", out isNewInstance);

            if (!isNewInstance)
            {
                var toastXml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText01);
                toastXml.GetElementsByTagName("text")[0].AppendChild(toastXml.CreateTextNode("WarThunderChatTranslator 已在运行，请勿开启新实例。"));
                var toast = new ToastNotification(toastXml);
                ToastNotificationManager.CreateToastNotifier().Show(toast);
                Environment.Exit(0);
                return;
            }
            this.InitializeComponent();
            InitializeLogging();
            RegisterGlobalExceptionHandlers();
        }

        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            InitializeAppSettings();
            InitializeFloatWindow();
            InitializeTrayIcon();
        }

        private void InitializeFloatWindow()
        {
            try
            {
                _floatController = new FloatWindowController();
                _floatController.Init();
                _floatController.EnabledChanged += UpdateFloatWindowMenuItem;
            }
            catch (Exception ex)
            {
                logger?.Error($"初始化浮窗失败: {ex}");
            }
        }

        private void InitializeLogging()
        {
            logger = NLog.LogManager.GetCurrentClassLogger();
            logger.Info("--------程序启动--------");
            DeleteOldLogs();
        }

        private void RegisterGlobalExceptionHandlers()
        {
            TaskScheduler.UnobservedTaskException += (sender, e) => HandleException(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => HandleException(e.ExceptionObject as Exception);
            App.Current.UnhandledException += (sender, e) => HandleException(e.Exception);
        }

        private void InitializeAppSettings()
        {
            var defaultSettings = new Dictionary<string, string>
            {
                { "NetworkProxyMode", "Default" },
                { "ProxyAddress", "" },
                { "ProxyAccount", "" },
                { "ProxyPassword", "" },
                { "LastUpdateCheckDate", "从未" },
                { "TranslateAPI", "Microsoft" },
                { "TargetLanguage", "zh-CN" },
                { "FontFamily", "Segoe UI" },
                { "FontSize", "14" },
                { "FontStyle", "normal" },
                { "AllyFontColor", "#FF5472F2" },
                { "EnemyFontColor", "#FFF25A54" },
                { "SystemFontColor", "#FFD4A017" },
                { "NeutralFontColor", "#FFB6B6B6" },
                { "CoordFontColor", "#50FF00FF" },
                { "Theme", "Default" },
                { "CustomAI_BaseUrl", "" },
                { "CustomAI_ApiKey", "" },
                { "CustomAI_Model", "" },
                { "CustomAI_Endpoint", "/chat/completions" },
                { "CustomAI_SystemPrompt", "" },
                { "FloatWindow_Enabled", "false" },
                { "FloatWindow_DisplayDuration", "3" },
                { "FloatWindow_FadeSpeed", "0.5" },
                { "FloatWindow_Opacity", "20" },
                { "FloatWindow_ShowOriginal", "false" },
                { "FloatWindow_ShowChannelTag", "true" },
                { "FloatWindow_Pinned", "false" },
                { "FloatWindow_HideWhenGameInactive", "false" },
                { "FloatWindow_Position", "" },
                { "FloatWindow_Size", "" },
                { "FloatWindow_Outline", "false" },
                { "FloatWindow_OutlineColor", "#FFFFFFFF" },
                { "FloatWindow_OutlineWidth", "1" },
                { "FloatWindow_LineSpacing", "0" },
                { "FloatWindow_ClearMode", "exit" },
                { "FloatWindow_TogglePinByEnter", "true" },
                { "FloatWindow_EnterHoldMs", "500" },
                { "FloatWindow_ShowOnAltHold", "true" },
                { "FloatWindow_PerVehicleLayout", "true" },
                { "FloatWindow_HideOnSpawnScreen", "true" },
                { "FloatWindow_PollInterval", "2" },
            };

            foreach (var setting in defaultSettings)
            {
                if (ApplicationConfig.GetSettings(setting.Key) == null)
                {
                    ApplicationConfig.SaveSettings(setting.Key, setting.Value);
                }
            }

            // 旧默认色是网页样式配色、和游戏内不一致；只升级仍停留在旧默认值上的用户
            MigrateSettingIfUnchanged("AllyFontColor", "#FF5BC0DE", "#FF5472F2");
            MigrateSettingIfUnchanged("EnemyFontColor", "#FFD9534F", "#FFF25A54");
            MigrateSettingIfUnchanged("SystemFontColor", "#FF856404", "#FFD4A017");
            // 背景 85% 在游戏画面上太像一块面板，默认降到 20%（设置页可一键恢复）
            MigrateSettingIfUnchanged("FloatWindow_Opacity", "85", "20");

            logger.Info("初始化翻译器对象");
            TranslationHelper.init();
            logger.Info("翻译器对象初始化完成");
        }

        private static void MigrateSettingIfUnchanged(string key, string oldValue, string newValue)
        {
            if (ApplicationConfig.GetSettings(key) == oldValue)
            {
                ApplicationConfig.SaveSettings(key, newValue);
            }
        }

        private void InitializeTrayIcon()
        {
            var floatWindowCommand = (XamlUICommand)Resources["FloatWindowCommand"];
            floatWindowCommand.ExecuteRequested += (sender, args) =>
            {
                if (_floatController == null)
                {
                    return;
                }
                _floatController.SetEnabled(!_floatController.Enabled);
            };

            var showHideWindowCommand = (XamlUICommand)Resources["ShowHideWindowCommand"];
            showHideWindowCommand.ExecuteRequested += ToggleMainWindowVisibility;

            var exitApplicationCommand = (XamlUICommand)Resources["ExitApplicationCommand"];
            exitApplicationCommand.ExecuteRequested += (sender, args) => ExitApplication();

            TrayIcon = (TaskbarIcon)Resources["TrayIcon"];
            TrayIcon.ForceCreate();

            UpdateFloatWindowMenuItem(_floatController != null && _floatController.Enabled);

            CoreApplication.Exiting += (sender, e) => ExitApplication();
        }

        private void UpdateFloatWindowMenuItem(bool isOn)
        {
            if (TrayIcon?.ContextFlyout is Microsoft.UI.Xaml.Controls.MenuFlyout flyout)
            {
                foreach (var item in flyout.Items)
                {
                    if (item is Microsoft.UI.Xaml.Controls.MenuFlyoutItem mfi && Equals(mfi.Tag, "FloatWindow"))
                    {
                        // WinUI 的 MenuFlyoutItem 没有 IsChecked：用图标切换表示状态
                        mfi.Icon = isOn
                            ? new Microsoft.UI.Xaml.Controls.FontIcon
                            {
                                Glyph = "\uE73E", // Segoe Fluent Icons: CheckMark
                                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")
                            }
                            : new Microsoft.UI.Xaml.Controls.SymbolIcon { Symbol = Microsoft.UI.Xaml.Controls.Symbol.View };
                    }
                }
            }
        }

        private void ToggleMainWindowVisibility(XamlUICommand sender, ExecuteRequestedEventArgs args)
        {
            if (m_window == null)
            {
                InitializeMainWindow();
                return;
            }

            if (!m_window.Visible)
            {
                m_window.Show();
            }
        }

        private void InitializeMainWindow()
        {
            m_window = new MainWindow();

            var theme = ApplicationConfig.GetSettings("Theme") ?? "Default";
            ElementTheme SettingsTheme = theme switch
            {
                "Light" => ElementTheme.Light,
                "Dark" => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };

            ApplicationConfig.SaveSettings("Theme", theme);

            themeService = new ThemeService();
            themeService.Initialize(m_window);
            themeService.ConfigBackdrop(BackdropType.AcrylicThin);
            themeService.ConfigElementTheme(SettingsTheme);
            themeService.ConfigTitleBar(new TitleBarCustomization
            {
                TitleBarWindowType = TitleBarWindowType.AppWindow,
                LightTitleBarButtons = new TitleBarButtons { ButtonBackgroundColor = Colors.Transparent },
                DarkTitleBarButtons = new TitleBarButtons { ButtonBackgroundColor = Colors.Transparent }
            });

            CenterWindow(m_window);

            m_window.Closed += (sender, args) =>
            {
                if (HandleClosedEvents)
                {
                    args.Handled = true;
                    m_window.Hide();
                }
            };
            m_window.Show();
        }

        private static void CenterWindow(Window window)
        {
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
            var displayArea = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(windowId, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);

            if (appWindow is not null && displayArea is not null)
            {
                var CenteredPosition = appWindow.Position;
                CenteredPosition.X = displayArea.WorkArea.X + (displayArea.WorkArea.Width - appWindow.Size.Width) / 2;
                CenteredPosition.Y = displayArea.WorkArea.Y + (displayArea.WorkArea.Height - appWindow.Size.Height) / 2;
                appWindow.Move(CenteredPosition);
            }
        }

        public bool HandleClosedEvents { get; set; } = true;

        private void ExitApplication()
        {
            HandleClosedEvents = false;
            try
            {
                _floatController?.Dispose();
            }
            catch (Exception)
            { 

            }
            try
            {
                TrayIcon?.Dispose();
            }
            catch (Exception)
            {

            }
            try
            {
                m_window?.Close();
            }
            catch (Exception)
            {

            }
            Application.Current.Exit();
            Environment.Exit(0);
        }

        private void DeleteOldLogs()
        {
            try
            {
                string logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WTChatTranslator", "Log");
                string logFilePrefix = "Log-WTChatTranslator-";
                DateTime deletionDate = DateTime.Now.AddDays(-3);

                foreach (var logFile in Directory.EnumerateFiles(logDirectory, $"{logFilePrefix}*.log"))
                {
                    var dateString = Path.GetFileName(logFile)?.Substring(logFilePrefix.Length, 10);
                    if (DateTime.TryParseExact(dateString, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out DateTime logDate) && logDate <= deletionDate)
                    {
                        File.Delete(logFile);
                        logger.Info("删除过期日志: " + Path.GetFileName(logFile));
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Error(ex.ToString());
            }
        }

        private void HandleException(Exception ex)
        {
            logger.Error(ex.ToString());

            var toastXml = ToastNotificationManager.GetTemplateContent(ToastTemplateType.ToastText01);
            toastXml.GetElementsByTagName("text")[0].AppendChild(toastXml.CreateTextNode(ex.Message + ex.StackTrace));
            var toast = new ToastNotification(toastXml);
            ToastNotificationManager.CreateToastNotifier().Show(toast);
        }
    }
}
