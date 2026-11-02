using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace WarThunderChatTranslator.FloatWindow
{
    /// <summary>
    /// Alt 按住侦测：全局 GetAsyncKeyState 轮询（30ms），上报"开始按住 / 松开"两个边沿。
    /// 按住期间必须游戏一直在前台：中途 Alt+Tab 切走按松开处理，
    /// 免得把浮窗留在别的程序上面。无需键盘钩子与消息泵。
    /// </summary>
    public sealed class AltHoldWatcher
    {
        private const int VK_MENU = 0x12; // 左右 Alt 都算
        private const int PollIntervalMs = 30;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private readonly object _gate = new object();
        private volatile bool _running;
        private Thread _thread;
        private bool _held;

        /// <summary>按住状态变化：true=开始按住，false=松开（或游戏失去前台）。</summary>
        public event Action<bool> HoldChanged;

        public void Start()
        {
            lock (_gate)
            {
                if (_running)
                {
                    return;
                }
                _running = true;
                _held = false;
                _thread = new Thread(Run) { IsBackground = true, Name = "WctAltHold" };
                _thread.Start();
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                if (!_running)
                {
                    return;
                }
                _running = false;
            }

            // 停止时若还处在按住状态，补一次松开，否则浮窗会一直挂着
            if (_held)
            {
                _held = false;
                Raise(false);
            }
        }

        private void Run()
        {
            bool reported = false;
            while (_running)
            {
                Thread.Sleep(PollIntervalMs);
                bool raw;
                bool fg;
                try
                {
                    raw = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                    fg = GameFocusWatcher.IsGameInForeground();
                }
                catch
                {
                    continue; // 单轮失败忽略
                }

                bool down = raw && fg;

                // 按住 Alt 但判定"游戏不在前台"：不弹窗，只记一次，方便排查前台判定
                if (raw && !fg && !reported)
                {
                    reported = true;
                    try
                    {
                        NLog.LogManager.GetCurrentClassLogger()
                            .Info("alt held but game not foreground, peek ignored");
                    }
                    catch
                    {
                        // 日志失败不影响侦测
                    }
                }
                if (!raw)
                {
                    reported = false;
                }

                if (down == _held)
                {
                    continue;
                }
                _held = down;
                Raise(down);
            }
        }

        private void Raise(bool value)
        {
            try
            {
                HoldChanged?.Invoke(value);
            }
            catch
            {
                // 订阅者异常不影响侦测
            }
        }
    }
}
