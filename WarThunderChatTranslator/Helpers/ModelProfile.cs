using System;
using System.Linq;
using Newtonsoft.Json;
using WarThunderChatTranslator.Configurations;

namespace WarThunderChatTranslator.Helpers;

internal sealed record ModelProfile(string Id, string BaseUrl, string Model, string Endpoint)
{
    public const string OrderKey = "AI_FallbackOrder";
    public const string EnabledKey = "AI_FallbackEnabled";
    [JsonIgnore] public string Label => $"{Model} · {BaseUrl}{Endpoint}";

    internal static string[] Order => (ApplicationConfig.GetSettings(OrderKey) ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();

    internal static bool Enabled => ApplicationConfig.GetSettings(EnabledKey) == "true";

    internal static ModelProfile Read(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return null;
        var json = ApplicationConfig.GetSettings("AI_Profile_" + id);
        if (json == null) return null;
        try
        {
            var p = JsonConvert.DeserializeObject<ModelProfile>(json);
            return p?.Id == id && !string.IsNullOrWhiteSpace(p.BaseUrl) && !string.IsNullOrWhiteSpace(p.Model) ? p : null;
        }
        catch (JsonException) { return null; }
    }

    internal static ModelProfile[] Active() => Enabled
        ? Order.Select(Read).Where(p => p != null).ToArray()
        : Array.Empty<ModelProfile>();
}
