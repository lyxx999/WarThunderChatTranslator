using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WarThunderChatTranslator.Entities;

namespace WarThunderChatTranslator.Helpers;

internal sealed class PlayerColors
{
    // 兼容旧版颜色规则及 squad:#RRGGBB。小队成员统一跟随小队色。
    private static readonly Regex Line = new(
        @"^(?:(self|squad)(?::(#[0-9a-fA-F]{6}))?|(#[0-9a-fA-F]{6}))\s+(.{1,160})$");
    private readonly List<(Regex Pattern, PlayerStyle Style)> rules;

    private readonly ConcurrentDictionary<string, PlayerStyle> cache = new();
    private static readonly PlayerStyle NoMatch = new(PlayerRole.Custom);
    public int Count => rules.Count;

    private PlayerColors(List<(Regex Pattern, PlayerStyle Style)> ordered) => rules = ordered;

    internal static string Format(PlayerStyle style, string pattern)
    {
        string token = style.Role switch
        {
            PlayerRole.Self => "self",
            PlayerRole.Squadmate => "squad",
            _ => null
        };
        if (token == null) token = style.Override ?? PlayerStyle.CustomGold;
        else if (style.Role == PlayerRole.Self && style.Override != null) token += ":" + style.Override;
        return token + " " + pattern.Trim();
    }

    internal static bool TryRead(string line, out PlayerStyle style, out string pattern)
    {
        var match = Line.Match(line.Trim());
        pattern = match.Groups[4].Value;
        style = match.Groups[1].Value switch
        {
            "self" => new(PlayerRole.Self, match.Groups[2].Success ? match.Groups[2].Value : null),
            "squad" => new(PlayerRole.Squadmate),
            _ => new(PlayerRole.Custom, match.Groups[3].Value)
        };
        return match.Success;
    }

    public static PlayerColors Parse(string text)
    {
        var parsed = new List<(Regex Pattern, PlayerStyle Style)>();
        if ((text?.Length ?? 0) > 3800) throw new FormatException("规则总长度不能超过 3800 字符。");
        int line = 0;
        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Replace('\r','\n').Split('\n'))
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (parsed.Count >= 50) throw new FormatException("最多支持 50 条规则。");
            if (!TryRead(raw, out var style, out var pattern))
                throw new FormatException($"第 {line} 行请检查颜色和正则表达式（最多 160 字符）。");
            try
            {
                var regex = new Regex(pattern, RegexOptions.IgnoreCase |
                    RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(8));
                parsed.Add((regex, style));
            }
            catch (ArgumentException) { throw new FormatException($"第 {line} 行正则无效，原有设置未改变。"); }
        }
        // OrderBy 是稳定排序，只调整匹配优先级，不改变编辑器中的保存顺序。
        return new PlayerColors(parsed.OrderBy(rule => rule.Style.Role switch
        {
            PlayerRole.Self => 0,
            PlayerRole.Squadmate => 1,
            _ => 2
        }).ToList());
    }

    // 角色示例只取配色，无需从正则反推或展示玩家的昵称。
    internal PlayerStyle FirstFor(PlayerRole role)
    {
        foreach (var rule in rules)
            if (rule.Style.Role == role) return rule.Style;
        return null;
    }

    public PlayerStyle Match(string sender)
    {
        if (string.IsNullOrEmpty(sender) || sender.Length > 256 || Count == 0) return null;
        if (cache.Count > 1024) cache.Clear();
        var style = cache.GetOrAdd(sender, name =>
        {
            foreach (var rule in rules)
            {
                try { if (rule.Pattern.IsMatch(name)) return rule.Style; }
                catch (RegexMatchTimeoutException) { return NoMatch; }
            }
            return NoMatch;
        });
        return ReferenceEquals(style, NoMatch) ? null : style;
    }
}
