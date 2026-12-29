using System;

namespace WarThunderChatTranslator.Entities;

public enum PlayerRole { Custom, Self, Squadmate }

// A missing override follows the current palette rather than copying its color when saved.
public sealed record PlayerStyle(PlayerRole Role, string Override = null)
{
    public const string SquadGreen = "#0FFF0E";
    public const string SelfTeamDefault = "#FF95B7FF";
    public const string CoordDefault = "#FF969650";
    public const string CustomGold = "#DDA339";

    public T NameColor<T>(T system, T squad, Func<string, T> brush) where T : class =>
        Role == PlayerRole.Squadmate ? squad :
        Override != null ? brush(Override) :
        Role == PlayerRole.Self ? system : brush(CustomGold);

    // 仅返回角色和频道覆盖的颜色，空值由调用方沿用原有阵营、无线电或正文配色。
    // 频道只影响本条消息，不把临时小队身份写入昵称匹配缓存。
    public static (T Channel, T Name, T Body) Resolve<T>(PlayerStyle style, string mode, bool radio,
        T system, T ally, T selfTeam, T neutral, T squad, Func<string, T> brush) where T : class
    {
        if (style?.Role == PlayerRole.Self)
        {
            // 本人的频道标识和昵称始终用本人色，只有正文随频道变化。
            var self = style.NameColor(system, squad, brush);
            if (ChatMessage.IsSquadChannel(mode)) return (self, self, squad);
            if (ChatMessage.IsAllChannel(mode)) return (self, self, neutral);
            return (self, self, !radio && ChatMessage.IsTeamChannel(mode) ? selfTeam : ally);
        }

        if (style?.Role == PlayerRole.Squadmate || ChatMessage.IsSquadChannel(mode))
            return (squad, squad, squad);

        var name = style?.NameColor(system, squad, brush);
        return (name, name, null);
    }
}
