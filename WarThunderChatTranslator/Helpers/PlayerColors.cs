using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WarThunderChatTranslator.Helpers
{
    internal sealed class PlayerColors
    {
        private readonly List<(Regex Pattern, string Color)> rules = new();
        private readonly ConcurrentDictionary<string,string> cache = new();
        public int Count => rules.Count;
        public static PlayerColors Parse(string text)
        {
            var result = new PlayerColors();
            if ((text?.Length ?? 0) > 3500) throw new FormatException("规则总长度不能超过 3500 字符。");
            int line = 0;
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Replace('\r','\n').Split('\n'))
            {
                line++;
                var s = raw.Trim();
                if (s.Length == 0) continue;
                if (result.Count >= 50) throw new FormatException("最多支持 50 条规则。");
                var match = Regex.Match(s, @"^(#[0-9a-fA-F]{6})\s+(.{1,160})$");
                if (!match.Success) throw new FormatException($"第 {line} 行请填写 #RRGGBB 和正则表达式（最多 160 字符），中间用空格分隔。");
                try
                {
                    var regex = new Regex(match.Groups[2].Value, RegexOptions.IgnoreCase |
                        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(8));
                    result.rules.Add((regex, match.Groups[1].Value));
                }
                catch (ArgumentException) { throw new FormatException($"第 {line} 行正则无效，原有设置未改变。"); }
            }
            return result;
        }

        public string Match(string sender)
        {
            if (string.IsNullOrEmpty(sender) || sender.Length > 256 || Count == 0) return null;
            if (cache.Count > 1024) cache.Clear();
            var color = cache.GetOrAdd(sender, name =>
            {
                foreach (var rule in rules)
                {
                    try { if (rule.Pattern.IsMatch(name)) return rule.Color; }
                    catch (RegexMatchTimeoutException) { return ""; }
                }
                return "";
            });
            return color == "" ? null : color;
        }
    }
}
