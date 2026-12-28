using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WarThunderChatTranslator.Entities;
using WarThunderChatTranslator.Helpers;

namespace WarThunderChatTranslator.FloatWindow
{
    /// <summary>
    /// 内置轮询器：仅当浮窗启用时运行，按 IntervalSeconds（默认 2 秒）拉取一次游戏消息。
    /// 发现新消息时触发 MessagesReceived（传入全部近期消息，时间序、最新在最后）。
    /// 环境变量 WCT_FAKE_CHAT=1 时注入假消息（开发测试用，不产生 AI 调用）。
    /// </summary>
    public sealed class ChatPoller
    {
        public const double MinIntervalSeconds = 0.1;
        public const double MaxIntervalSeconds = 10;
        public const double DefaultIntervalSeconds = 2;

        private double _intervalSeconds = DefaultIntervalSeconds;
        private readonly object _gate = new object();
        private readonly HashSet<int> _seenIds = new HashSet<int>();
        private long _lastMaxTime;
        private bool? _matchState; // null=未定，true=对局中，false=菜单
        private string _vehicleKind;   // 已生效的载具类型（null=未定/不在对局）
        private string _kindCandidate; // 连续读到才算数，避免加载/重生的短暂读数把位置跳走
        private int _kindHits;
        private bool? _spawned;   // 场上有没有自己的黄标（null=标记闪烁或请求失败，保持原样）
        private bool _spawnCandidate;
        private int _spawnHits;
        private bool _spawnGate;  // 对外结论：对局中且还没出生 → 浮窗该因没出生而收起
        private bool _polling;
        private Timer _timer;
        private int _fakeSeq;

        public event Action<IReadOnlyList<ChatMessage>> MessagesReceived;

        /// <summary>进入对局（地图加载完成，可能早于第一条聊天）。</summary>
        public event Action MatchStarted;

        /// <summary>退出对局（回到菜单，或游戏关闭）。</summary>
        public event Action MatchEnded;

        /// <summary>
        /// 对局中所开载具类型发生变化（"air"/"tank"/"naval"）；
        /// 离开对局或游戏关闭时上报 null。仅在值稳定后触发（见 <see cref="ProbeVehicleKindAsync"/>）。
        /// </summary>
        public event Action<string> VehicleKindChanged;

        /// <summary>
        /// "浮窗该不该因为还没出生而隐藏"发生变化。true = 确在对局中、但场上没有自己的黄标
        /// （选车、阵亡等待重生、观战队友、刚点下加入战斗的加载几秒）；
        /// false = 已出生，或者已经不在对局（车库/结算不受这道门影响，见 <see cref="ChatService.ProbeSelfSpawnedAsync"/>）。
        /// </summary>
        public event Action<bool> SpawnGateChanged;

        /// <summary>当前对外生效的结论（组合了对局状态，浮窗直接照这个走）。</summary>
        public bool SpawnGateHidden
        {
            get
            {
                lock (_gate)
                {
                    return _spawnGate;
                }
            }
        }

        /// <summary>
        /// 轮询间隔（秒）：改这里只换定时器节奏，不重置会话状态（不会把旧消息重新当成新消息报一遍）。
        /// 间隔越短消息越及时，但每轮要打 4 个游戏接口，请求次数与占用成正比；0.1~10 秒之外的取值按边界截断。
        /// </summary>
        public double IntervalSeconds
        {
            get
            {
                return _intervalSeconds;
            }
            set
            {
                double v = Math.Clamp(value, MinIntervalSeconds, MaxIntervalSeconds);
                if (v == _intervalSeconds)
                {
                    return;
                }

                _intervalSeconds = v;
                var t = _timer;
                if (t != null)
                {
                    t.Change(ToInterval(), ToInterval());
                }
            }
        }

        private TimeSpan ToInterval() => TimeSpan.FromSeconds(_intervalSeconds);

        public void Start()
        {
            Stop();
            lock (_gate)
            {
                _seenIds.Clear();
                _lastMaxTime = 0;
                _matchState = null;
                _vehicleKind = null;
                _kindCandidate = null;
                _kindHits = 0;
                _spawned = null;
                _spawnCandidate = false;
                _spawnHits = 0;
                _spawnGate = false;
            }
            _timer = new Timer(_ => _ = TickAsync(), null, TimeSpan.Zero, ToInterval());
        }

        public void Stop()
        {
            var t = _timer;
            _timer = null;
            t?.Dispose();
        }

        /// <summary>会话切换（进/出对局、游戏关闭）：清空时间水位与已见 ID 集合。</summary>
        private void ResetSessionState()
        {
            lock (_gate)
            {
                _seenIds.Clear();
                _lastMaxTime = 0;
            }
        }

        private async Task TickAsync()
        {
            lock (_gate)
            {
                if (_polling)
                {
                    return;
                }
                _polling = true;
            }

            try
            {
                var boundary = ProbeMatchStateAsync();
                List<ChatMessage> messages =
                    Environment.GetEnvironmentVariable("WCT_FAKE_CHAT") == "1"
                        ? FakeMessages()
                        : await ChatService.FetchRawAsync(0);

                // 对局状态探测必须在本轮无条件执行（退出对局后聊天缓冲为空，
                // 若放在消息处理之后会被提前 return 跳过）
                await boundary;
                var vehicle = ProbeVehicleKindAsync();
                var spawn = ProbeSelfSpawnedAsync();

                // 隐藏期间先确认本轮是否已经出生，避免新消息在解除隐藏前被记为已见。
                // 正常战斗时仍立即显示原文，不等载具和地图接口。
                bool waitForSpawn = _spawnGate;
                if (!waitForSpawn) PublishRaw(messages);
                await spawn;
                SyncSpawnGate();
                if (waitForSpawn) PublishRaw(messages);
                await vehicle;
            }
            catch
            {
                // 游戏可能正在关闭。
            }
            finally
            {
                lock (_gate) { _polling = false; }
            }
        }

        private void PublishRaw(List<ChatMessage> messages)
        {
            if (messages == null || messages.Count == 0)
            {
                return;
            }

            bool anyNew;
            long maxTime = messages.Max(m => m.Time);
            lock (_gate)
            {
                // 时间回退说明本批是上一局/上次会话的残留（早已显示过），只需静默重新播种。
                // 绝不能把它当成"一批新消息"上报：轮询 2 秒一轮，而显示时长可以到 60 秒，
                // 每轮都上报就会把浮窗的淡出倒计时一路往前推，浮窗永远不淡出。
                // （游戏重启/换局导致的 ID 复用，由下面的对局边界归零负责。）
                bool regressed = _lastMaxTime > 0 && maxTime < _lastMaxTime;
                if (regressed)
                {
                    _seenIds.Clear();
                }
                _lastMaxTime = maxTime;

                anyNew = false;
                foreach (var m in messages)
                {
                    if (_seenIds.Add(m.Id) && !regressed)
                    {
                        anyNew = true;
                    }
                }

                if (_seenIds.Count > 1000)
                {
                    // 防止无界增长：只保留本轮消息（同样不制造"新消息"）
                    _seenIds.Clear();
                    foreach (var m in messages)
                    {
                        _seenIds.Add(m.Id);
                    }
                }
            }

            if (anyNew)
            {
                MessagesReceived?.Invoke(messages);
            }
        }

        /// <summary>
        /// 对局状态监视：/map_info.json 的 valid 字段（实测：对局中 true，菜单 false）。
        /// 状态跳变时触发 MatchStarted / MatchEnded（假聊天模式跳过）。
        /// </summary>
        private async Task ProbeMatchStateAsync()
        {
            if (Environment.GetEnvironmentVariable("WCT_FAKE_CHAT") == "1")
            {
                return;
            }

            bool? state = await ChatService.ProbeMatchStateAsync();
            if (!state.HasValue)
            {
                // 端口不可达（游戏关闭）：若之前在对局中，视为退出对局。
                // 注意只在"真的离开对局"这一跃迁上清状态：map_info 单独不可达时
                // 每轮都清空已见集合，会让所有消息每轮都被当成新消息（浮窗永不淡出）。
                bool wasInMatch = _matchState == true;
                _matchState = null;
                if (wasInMatch)
                {
                    ResetSessionState();
                    MatchEnded?.Invoke();
                }
                return;
            }

            bool wasMatch = _matchState == true;
            _matchState = state.Value;
            if (_matchState == wasMatch)
            {
                return;
            }

            // 对局边界：游戏聊天消息 ID 会被下一局复用，时间戳也重新计数，
            // 必须在这里归零水位与已见集合（否则新消息会被误判成"已见过"而漏报）
            ResetSessionState();
            if (state.Value)
            {
                MatchStarted?.Invoke();
            }
            else
            {
                MatchEnded?.Invoke();
            }
        }

        /// <summary>
        /// 载具类型监视：只在真正对局中判定（"naval" 是"对局中读不到 indicators"的排除结果，
        /// 菜单里读不到并不代表是船）。读数要连续稳定若干轮才切换：刚进对局与阵亡重生时
        /// indicators 会短暂无效，按 2 秒一轮算，air/tank 连读 3 轮（6 秒）、naval 连读 5 轮（10 秒）
        /// 才生效，免得浮窗位置在重生间隙里来回跳。
        /// </summary>
        private async Task ProbeVehicleKindAsync()
        {
            if (Environment.GetEnvironmentVariable("WCT_FAKE_CHAT") == "1")
            {
                return;
            }

            string kind = _matchState == true ? await ChatService.ProbeVehicleKindAsync() : null;
            if (kind == _vehicleKind)
            {
                _kindCandidate = null;
                _kindHits = 0;
                return;
            }

            if (kind == _kindCandidate)
            {
                _kindHits++;
            }
            else
            {
                _kindCandidate = kind;
                _kindHits = 1;
            }

            if (_kindHits < (kind == ChatService.NavalKind ? 5 : 3))
            {
                return;
            }

            _vehicleKind = kind;
            _kindCandidate = null;
            _kindHits = 0;
            VehicleKindChanged?.Invoke(kind);
        }

        /// <summary>
        /// 出生状态监视：黄标在=已出生，无黄标且未闪烁时算"还没出生"（选车、观战、加载几秒）。
        /// 结论要连续稳定若干轮才切换——出生连读 1 轮（立刻，一出生就该看得到翻译），
        /// 回到"没出生"连读 2 轮（默认 2 秒间隔即 4 秒，躲开被击毁瞬间与接口抖动）；
        /// 标记闪烁或请求失败（null）时保持已确认状态。按轮数算，所以轮询间隔调小后确认也同步变快。
        /// </summary>
        private async Task ProbeSelfSpawnedAsync()
        {
            if (Environment.GetEnvironmentVariable("WCT_FAKE_CHAT") == "1")
            {
                return;
            }

            bool? spawned = await ChatService.ProbeSelfSpawnedAsync();
            if (!spawned.HasValue)
            {
                _spawnHits = 0;
                return;
            }

            bool value = spawned.Value;
            if (value == _spawned)
            {
                _spawnCandidate = value;
                _spawnHits = 0;
                return;
            }

            if (value == _spawnCandidate)
            {
                _spawnHits++;
            }
            else
            {
                _spawnCandidate = value;
                _spawnHits = 1;
            }

            if (_spawnHits < (value ? 1 : 2))
            {
                return;
            }

            _spawned = value;
            _spawnHits = 0;
        }

        /// <summary>
        /// 把"对局中 + 没有自己的黄标"合成对外结论，每轮都算一次，只在变化时通知。
        /// 每轮都算是必须的：出对局时黄标读数不会再变（车库里根本没这个条目），
        /// 只靠出生状态自己的边沿会让浮窗在退出对局后一直藏着回不来。
        /// </summary>
        private void SyncSpawnGate()
        {
            bool hide = _matchState == true && _spawned == false;
            if (hide == _spawnGate)
            {
                return;
            }

            _spawnGate = hide;
            SpawnGateChanged?.Invoke(hide);
        }

        private List<ChatMessage> FakeMessages()
        {
            _fakeSeq++;
            int now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string[] texts = { "push now!", "they are rotating to the west", "low ammo, falling back", "need backup", "gg" };
            string[] senders = { "EnemyPlayer", "AllyPlayer" };

            var list = new List<ChatMessage>();
            int count = 1 + (_fakeSeq % 3);
            for (int i = 0; i < count; i++)
            {
                string sender = senders[(_fakeSeq + i) % senders.Length];
                string text = texts[(_fakeSeq + i) % texts.Length];
                list.Add(new ChatMessage
                {
                    Id = _fakeSeq * 1000 + i,
                    Msg = text,
                    Sender = sender,
                    Enemy = sender == "EnemyPlayer",
                    Mode = "Global",
                    Time = now + i,
                    TranslatedMessage = "（测试）" + text
                });
            }
            return list;
        }
    }
}
