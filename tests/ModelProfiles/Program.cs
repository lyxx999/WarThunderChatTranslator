using System;
using System.Collections.Generic;
using System.Linq;
using WarThunderChatTranslator.Helpers;
using static WarThunderChatTranslator.Configurations.ApplicationConfig;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

var a = new ModelProfile(Guid.NewGuid().ToString("N"), "https://a.example/v1", "A", "/chat/completions");
var b = new ModelProfile(Guid.NewGuid().ToString("N"), "https://b.example/v1", "B", "/chat/completions");
var c = new ModelProfile(Guid.NewGuid().ToString("N"), "https://c.example/v1", "C", "/chat/completions");
void Seed(bool chain)
{
    Store.Clear();
    a.Save("a"); b.Save("b"); c.Save("c");
    SaveSettings("AI_ProfileIds", $"{a.Id},{b.Id},{c.Id}");
    SaveSettings("AI_FallbackOrder", $"{b.Id},{a.Id}");
    SaveSettings("AI_FallbackEnabled", chain ? "true" : "false");
    SaveSettings("CustomAI_BaseUrl", a.BaseUrl + "/");
    SaveSettings("CustomAI_Model", a.Model);
    SaveSettings("CustomAI_ApiKey", "a");
}
Seed(true);
var models = ModelProfile.Load();
Check(models.Select(p => p.Model).SequenceEqual(new[]{"B","A","C"}), "preserve priority");
Check(models[0].Enabled && models[1].Enabled && !models[2].Enabled, "preserve opted-in models");
(models[0] with { Enabled=false }).Save();
ModelProfile.SaveOrder(models.AsEnumerable().Reverse());
var reload = ModelProfile.Load();
Check(reload.Select(p=>p.Key).SequenceEqual(new[]{"c","a","b"}) && !reload[2].Enabled, "keys follow model after reorder");
Seed(false);
models=ModelProfile.Load();
Check(models.Count==3 && models.Single(p=>p.Enabled).Id==a.Id, "single active, dormant backups disabled");
Seed(false);
SaveSettings("CustomAI_ApiKey", "new");
models=ModelProfile.Load();
Check(models.Count==4 && models.Single(p=>p.Enabled).Key=="new", "same endpoint with a different key");
ModelProfile.SaveOrder(Array.Empty<ModelProfile>());
foreach(var p in models) p.Delete();
Check(ModelProfile.Load().Count==0, "deleting all survives restart");
Store.Clear();
Check(ModelProfile.Load().Count==0, "blank installation");

foreach (var provider in new[] { "Microsoft", "Yandex", "Google" })
{
    var builtIn = ModelProfile.BuiltIn(b.Id, provider, true);
    b.Save("old-key");
    builtIn.Save();
    a.Save("first-key");
    ModelProfile.SaveOrder(new[]{a with { Enabled = true }, builtIn});
    var restored = ModelProfile.Load();
    Check(restored.Count == 2 && restored[0].Key == "first-key" && !restored[0].IsBuiltIn &&
        restored[1] == builtIn && restored[1].Key == "" && !Store.ContainsKey("AI_Key_" + b.Id),
        provider + " mixed order, no credentials");
    (builtIn with { Enabled = false }).Save();
    Check(!ModelProfile.Load()[1].Enabled, provider + " toggle");
}

namespace WarThunderChatTranslator.Configurations
{
    internal static class ApplicationConfig
    {
        internal static readonly Dictionary<string,string> Store = new();
        internal static string GetSettings(string key) => Store.GetValueOrDefault(key);
        internal static void SaveSettings(string key, string value) => Store[key] = value;
        internal static void Remove(string key) => Store.Remove(key);
    }
}
