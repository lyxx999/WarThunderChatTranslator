using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WarThunderChatTranslator.Entities
{
    public class ChatMessage
    {
        public int Id { get; set; }
        public string Msg { get; set; }
        public string Sender { get; set; }
        public bool Enemy { get; set; }
        public string Mode { get; set; }

        // gamechat.mode 是本地化频道名。只比较频道字段，避免正文或昵称误触发。
        private static readonly HashSet<string> SquadChannels = new(StringComparer.OrdinalIgnoreCase)
        {
            "小队", "小隊", "Squad", "Escouade", "Plotone", "Staffel", "Escuadrón", "Отряд",
            "Oddział", "Skupině", "Manga", "分隊", "Esquadrão", "Загін", "Odred", "osztag",
            "편대", "Звяз", "Detașament", "Biên đội"
        };

        // 与 lang/menu_chat.csv 中的 chat/team 和 chat/all 对齐。
        private static readonly HashSet<string> TeamChannels = new(StringComparer.OrdinalIgnoreCase)
        {
            "友军", "隊伍", "Team", "Équipe", "Squadra", "Equipo", "Команда", "Drużyna",
            "Spojencům", "Takım", "チーム", "Equipe", "Tim", "csapat", "아군", "Каманда", "Echipă", "Đội"
        };

        private static readonly HashSet<string> AllChannels = new(StringComparer.OrdinalIgnoreCase)
        {
            "所有人", "全部", "All", "Tous", "Tutto", "Alle", "Todos", "Все", "Wszyscy",
            "Všem", "Hepsi", "全員", "Всі", "Svi", "mindenki", "전체", "Усе", "Toți", "Tất cả"
        };

        private static string ChannelName(string mode) => (mode ?? "").Replace("\t", "").Trim();

        public static bool IsSquadChannel(string mode) => SquadChannels.Contains(ChannelName(mode));

        public static bool IsTeamChannel(string mode) => TeamChannels.Contains(ChannelName(mode));

        public static bool IsAllChannel(string mode) => AllChannels.Contains(ChannelName(mode));

        public static string FormatChannel(string mode, bool show)
        {
            var name = ChannelName(mode);
            return show && name.Length > 0 ? $"[{name}] " : "";
        }

        // 只拆分正文，不处理频道、昵称或时间。原文、译文及预览共用相同的坐标规则。
        private static readonly Regex CoordPattern = new(
            @"[[［][A-Za-z]{1,3}[0-9]{1,3}[^[\]］]{0,20}[]］]", RegexOptions.Compiled);

        public static IEnumerable<(string Text, T Color)> BodyParts<T>(string text, T body, T coord)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            int start = 0;
            foreach (Match match in CoordPattern.Matches(text))
            {
                if (match.Index > start) yield return (text[start..match.Index], body);
                yield return (match.Value, coord);
                start = match.Index + match.Length;
            }
            if (start < text.Length) yield return (text[start..], body);
        }

        public int Time { get; set; }
        public string TranslatedMessage { get; set; }

        /// <summary>无线电快捷指令（游戏原文带字距 \t，见 ChatService）。不是游戏字段，由本地判定填入。</summary>
        public bool Radio { get; set; }
    }
}
