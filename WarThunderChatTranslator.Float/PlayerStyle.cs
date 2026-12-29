using System;

namespace WarThunderChatTranslator.Entities;

public enum PlayerRole { Custom, Self, Squadmate }

// A missing override follows the current palette rather than copying its color when saved.
public sealed record PlayerStyle(PlayerRole Role, string Override = null)
{
    public const string SquadGreen = "#0FFF0E";
    public const string CustomGold = "#DDA339";

    public T NameColor<T>(T system, Func<string, T> brush) where T : class =>
        Override != null ? brush(Override) : Role switch
        {
            PlayerRole.Self => system,
            PlayerRole.Squadmate => brush(SquadGreen),
            _ => brush(CustomGold)
        };

    public T BodyColor<T>(T name, T ally) where T : class => Role switch
    {
        PlayerRole.Self => ally,
        PlayerRole.Squadmate => name,
        _ => null
    };
}
