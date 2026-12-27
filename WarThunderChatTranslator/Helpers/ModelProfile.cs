using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using static WarThunderChatTranslator.Configurations.ApplicationConfig;

namespace WarThunderChatTranslator.Helpers;

internal sealed record ModelProfile(string Id, string BaseUrl, string Model, string Endpoint, bool Enabled = false)
{
    private const string ListKey = "AI_ModelOrderV2";
    [JsonIgnore] public string Label => $"{Model} · {BaseUrl}{Endpoint}";
    [JsonIgnore] internal string Key => GetSettings("AI_Key_" + Id) ?? "";

    private static IEnumerable<string> Ids(string value) => (value ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries).Where(id => Guid.TryParseExact(id, "N", out _)).Distinct();

    private static ModelProfile Read(string id)
    {
        var json = GetSettings("AI_Profile_" + id);
        if (json == null) return null;
        try
        {
            var p = JsonConvert.DeserializeObject<ModelProfile>(json);
            return p?.Id == id && !string.IsNullOrWhiteSpace(p.BaseUrl) && !string.IsNullOrWhiteSpace(p.Model) ? p : null;
        }
        catch (JsonException) { return null; }
    }

    internal static List<ModelProfile> Load()
    {
        var order = GetSettings(ListKey);
        if (order != null)
            return Ids(order).Select(Read).Where(p => p != null).ToList();

        // Migrate once. A saved but unused provider must never start receiving chat on upgrade.
        var chain = GetSettings("AI_FallbackEnabled") == "true";
        var prior = Ids(GetSettings("AI_FallbackOrder")).ToList();
        var models = prior.Concat(Ids(GetSettings("AI_ProfileIds"))).Distinct()
            .Select(Read).Where(p => p != null)
            .Select(p => p with { Enabled = chain && prior.Contains(p.Id) }).ToList();
        var url = GetSettings("CustomAI_BaseUrl")?.Trim().TrimEnd('/');
        var name = GetSettings("CustomAI_Model")?.Trim();
        var path = NormalizePath(GetSettings("CustomAI_Endpoint"));
        var key = GetSettings("CustomAI_ApiKey") ?? "";
        if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(name))
        {
            var current = models.FirstOrDefault(p => p.BaseUrl.TrimEnd('/') == url && p.Model == name
                && NormalizePath(p.Endpoint) == path && p.Key == key);
            if (current == null)
            {
                current = new ModelProfile(Guid.NewGuid().ToString("N"), url, name, path);
                SaveSettings("AI_Key_" + current.Id, key);
                models.Add(current);
            }
            if (!chain)
            {
                models.Remove(current);
                models.Insert(0, current with { Enabled = true });
            }
        }
        foreach (var p in models) p.Save();
        SaveOrder(models);
        return models;
    }

    internal static string NormalizePath(string path) =>
        string.IsNullOrWhiteSpace(path) ? "/chat/completions" : "/" + path.Trim().TrimStart('/');

    internal void Save(string key = null)
    {
        SaveSettings("AI_Profile_" + Id, JsonConvert.SerializeObject(this));
        if (key != null) SaveSettings("AI_Key_" + Id, key);
    }

    internal void Delete()
    {
        Remove("AI_Key_" + Id);
        Remove("AI_Profile_" + Id);
    }

    internal static void SaveOrder(IEnumerable<ModelProfile> models) =>
        SaveSettings(ListKey, string.Join(",", models.Select(p => p.Id)));
}
