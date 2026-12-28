using System;
using System.Text.Json;

namespace WarThunderChatTranslator.Helpers;

internal static class SpawnMarker
{
    // true 已出生，false 选车或观战，null 本轮无法判定，保留上一次稳定状态。
    internal static bool? Read(string body)
    {
        using var map = JsonDocument.Parse(body);
        if (map.RootElement.ValueKind != JsonValueKind.Array) return null;

        foreach (var entry in map.RootElement.EnumerateArray())
        {
            if (!entry.TryGetProperty("icon", out var icon) || icon.GetString() != "Player")
                continue;

            if (entry.TryGetProperty("color", out var color) &&
                string.Equals(color.GetString(), "#faC81E", StringComparison.OrdinalIgnoreCase))
                return true;

            // 发无线电时自己的标记会短暂变蓝（实测 #043FFF，blink=2），
            // 此时颜色无法区分自己和正在观战的队友。
            if (entry.TryGetProperty("blink", out var blink) &&
                blink.ValueKind == JsonValueKind.Number && blink.GetDouble() > 0)
                return null;
        }
        return false;
    }
}
