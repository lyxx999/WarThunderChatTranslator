using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using WarThunderChatTranslator.Entities;

namespace WarThunderChatTranslator.Helpers
{
    /// <summary>
    /// 游戏消息共享管道：从游戏本地端口 8111 拉取、剥离颜色标签、翻译（带去重缓存）。
    /// 浏览器面板的 /gamechat 接口与浮窗内置轮询共用；翻译缓存保证同一条消息只调用一次 AI。
    /// </summary>
    public static class ChatService
    {
        private static readonly int GamePort = 8111;
        private static readonly string ColorPattern = @"<color(.*?)>(.*?)<\/color>";
        private static readonly ConcurrentDictionary<int, string> TranslationCache = new ConcurrentDictionary<int, string>();
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };

        /// <summary>
        /// 从游戏拉取消息（lastId=0 表示拉取全部近期消息）并翻译（已翻译的走缓存）。
        /// 游戏未运行或端口不可达时返回 null。
        /// </summary>
        public static async Task<List<ChatMessage>> FetchAndTranslateAsync(int lastId = 0)
        {
            string responseData;
            try
            {
                using var response = await Http.GetAsync($"http://127.0.0.1:{GamePort}/gamechat?lastId={lastId}");
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }
                responseData = await response.Content.ReadAsStringAsync();
            }
            catch
            {
                return null; // 游戏未运行 / 端口不可达
            }

            List<ChatMessage> chatMessages;
            try
            {
                chatMessages = JsonConvert.DeserializeObject<List<ChatMessage>>(responseData);
            }
            catch
            {
                return null;
            }

            if (chatMessages == null)
            {
                return null;
            }

            var tasks = chatMessages.Select(async message =>
            {
                // 无线电快捷指令取自游戏的本地化文案表，游戏会在每个字符之间插入 \t 做字距
                // （实测："注\t意\t战\t术\t地\t图！<color=#FF00FF50> [d5]</color>"），玩家手打的文字里没有 \t。
                // 但插字距只作用于中日文客户端（lang/ui.csv 里 Chinese / Traditional Chinese 每行都有 \t，
                // English / Russian / Korean 等一列都没有），所以这里覆盖不全，剩下的靠 RadioMessages 按文案兜底。
                // 判定必须在剥离 \t 之前做。
                message.Radio = (message.Msg ?? string.Empty).Contains('\t');

                message.Msg = Regex.Replace(message.Msg.Replace("\t", ""), ColorPattern, match => match.Groups[2].Value);
                message.Mode = message.Mode.Replace("\t", "");

                if (!TranslationCache.TryGetValue(message.Id, out string translatedMsg))
                {
                    try
                    {
                        var translationResult = await TranslationHelper.TranslateAsync(message.Msg);
                        translatedMsg = translationResult.Translation;
                        TranslationCache[message.Id] = translatedMsg;
                    }
                    catch
                    {
                        // 翻译失败不写缓存，下轮重试
                        translatedMsg = "(翻译失败) " + message.Msg;
                    }
                }

                message.TranslatedMessage = translatedMsg;
                message.PrettyMessage = $"{message.Sender}: {translatedMsg}";
            }).ToList();

            await Task.WhenAll(tasks);
            return chatMessages;
        }

        public static bool IsTranslated(int id) => TranslationCache.ContainsKey(id);

        /// <summary>
        /// 清空翻译缓存（对局边界调用）：游戏消息 ID 可能跨对局重复，
        /// 不清会导致新消息命中旧翻译。
        /// </summary>
        public static void ClearTranslationCache() => TranslationCache.Clear();

        /// <summary>
        /// 探测对局状态：游戏 /map_info.json 的 valid 字段
        /// （实测：对局中 true，菜单/结算 false，游戏关闭时端口不可达）。
        /// 返回 null 表示无法判定（游戏未运行/超时）。
        /// </summary>
        public static async Task<bool?> ProbeMatchStateAsync()
        {
            try
            {
                using var response = await Http.GetAsync($"http://127.0.0.1:{GamePort}/map_info.json");
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }
                string body = await response.Content.ReadAsStringAsync();
                // 响应形如 [{"valid" : true, ...}]，只取 valid 标志
                var m = System.Text.RegularExpressions.Regex.Match(body, "\"valid\"\\s*:\\s*(true|false)");
                if (m.Success)
                {
                    return m.Groups[1].Value == "true";
                }
                return null;
            }
            catch
            {
                return null; // 游戏未运行 / 端口不可达
            }
        }

        /// <summary>
        /// 探测当前所开载具类型（用于按类型分别记忆浮窗位置）：读游戏 /indicators。
        /// 实测该端点的 army 只有 "air" 与 "tank" 两种取值，**海上载具根本不出现在这里**
        /// （开船时 valid 直接是 false），所以 "naval" 是排除法得到的，调用方必须自己确认
        /// 确实在对局中才可信（菜单与阵亡重生/加载的短暂间隙同样读不到）。
        /// 返回 null 表示端口不可达；无法识别的 army 取值原样返回，将来游戏加类型也能自适应。
        /// </summary>
        public static async Task<string> ProbeVehicleKindAsync()
        {
            try
            {
                using var response = await Http.GetAsync($"http://127.0.0.1:{GamePort}/indicators");
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }
                string body = await response.Content.ReadAsStringAsync();
                var valid = Regex.Match(body, "\"valid\"\\s*:\\s*(true|false)");
                if (!valid.Success || valid.Groups[1].Value != "true")
                {
                    return NavalKind;
                }
                var army = Regex.Match(body, "\"army\"\\s*:\\s*\"([^\"]+)\"");
                if (!army.Success)
                {
                    return NavalKind;
                }
                string kind = new string(army.Groups[1].Value.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
                return kind.Length == 0 || kind.Length > 16 ? NavalKind : kind.ToLowerInvariant();
            }
            catch
            {
                return null; // 游戏未运行 / 端口不可达
            }
        }

        /// <summary>海上载具的判定值（/indicators 不提供，按"对局中读不到"排除得到）。</summary>
        public const string NavalKind = "naval";

        /// <summary>
        /// 探测"自己这台载具已经在场上"（已出生，而不是还在选车/重生界面）：看 /map_obj.json 里
        /// 有没有 icon:"Player" 且颜色为自己黄（#faC81E）的那条标记。实测（2026-10-02 珍珠港自定义战）：
        /// 已出生 → 黄标在；选车/重生界面 → 要么整个条目消失（空中载具、加载那几秒），
        /// 要么成了 #174DFF（地面载具在观战队友）。所以**没有黄标就是还没出生**，
        /// 不能把"没有 Player 条目"当成读不到——1.0.6.32 正是这样把选车界面整个漏掉的。
        /// 只有请求本身失败（游戏未运行、端口不可达、非 200）才返回 null。
        /// 调用方仍需自己确认确在对局中：车库里同样没有黄标，那边该按"不在对局"处理而不是"没出生"。
        /// </summary>
        public static async Task<bool?> ProbeSelfSpawnedAsync()
        {
            try
            {
                using var response = await Http.GetAsync($"http://127.0.0.1:{GamePort}/map_obj.json");
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }
                string body = await response.Content.ReadAsStringAsync();
                foreach (var entry in body.Split(new[] { "}," }, StringSplitOptions.None))
                {
                    if (!Regex.IsMatch(entry, "\"icon\"\\s*:\\s*\"Player\""))
                    {
                        continue;
                    }
                    var color = Regex.Match(entry, "\"color\"\\s*:\\s*\"([^\"]+)\"");
                    if (color.Success && string.Equals(color.Groups[1].Value, SelfMarkerColor,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        return true; // 黄标在 = 自己已经在场上
                    }
                }
                return false; // 端点应答了却没有黄标：还在选车/重生界面，或者正在加载
            }
            catch
            {
                return null; // 游戏未运行 / 端口不可达
            }
        }

        /// <summary>小地图上代表"自己"的那个标记的颜色。</summary>
        public const string SelfMarkerColor = "#faC81E";
    }
}
