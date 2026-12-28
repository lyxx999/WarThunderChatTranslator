using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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

var cases = new[] { new TestCase("A", "甲"), new TestCase("B", "乙") };
var targets = new[] { a, b with { Model = a.Model }, ModelProfile.BuiltIn(c.Id, "Microsoft", false) };
var calls = new List<string>();
Func<string, Task<TestReply>> MakeService(ModelProfile p) => text =>
{
    var id = p?.Id ?? "route";
    calls.Add($"{id}/{text}");
    if (id == b.Id) throw new InvalidOperationException("SECRET RESPONSE");
    return Task.FromResult(new TestReply(text, id, id == c.Id));
};
Task Execute(TranslationTestRun run, Func<bool> stop = null) =>
    run.RunAsync(MakeService, stop ?? (() => false), (_, _) => { }, _ => { });
var overall = new TranslationTestRun(cases, TestMode.Overall, Array.Empty<ModelProfile>(), null);
await Execute(overall);
Check(overall.Total == 2 && calls.SequenceEqual(new[] { "route/A", "route/B" }), "overall uses only the selected service route");

calls.Clear();
var single = new TranslationTestRun(cases, TestMode.Single, targets, b.Id);
await Execute(single);
Check(single.Total == 2 && calls.SequenceEqual(new[] { b.Id + "/A", b.Id + "/B" }) &&
    single.Summaries().Single() is { Failed: 2, AverageSuccessMs: null }, "direct disabled model by ID, no fallback");
var compare = new TranslationTestRun(cases, TestMode.Compare, targets, null);
calls.Clear();
await Execute(compare);
Check(compare.Total == 6 && calls.SequenceEqual(cases.SelectMany(t => targets.Select(p => $"{p.Id}/{t.Source}"))),
    "comparison includes disabled and built-in profiles, source first");
var summaries = compare.Summaries();
Check(summaries.Length == 3 && summaries[0].Success == 2 && summaries[0].AverageSuccessMs.HasValue &&
    summaries[1].Failed == 2 && summaries[2] is { Passthrough: 2, AverageSuccessMs: null },
    "duplicate model names stay distinct, successful latency excludes failures and passthroughs");
var exported = Newtonsoft.Json.JsonConvert.SerializeObject(new { summaries, rows = compare.Rows });
Check(!exported.Contains("SECRET") && !exported.Contains(".example"), "no raw exceptions or profile URLs in results");
var stopped = new TranslationTestRun(cases, TestMode.Compare, targets, null);
calls.Clear();
await Execute(stopped, () => calls.Count == 2);
Check(stopped.Rows.Count == 2 && stopped.Total == 6 && stopped.Summaries().Length == 2, "stop mid-sample, retain partial results");
Check(new TranslationTestRun(cases, TestMode.Compare, Array.Empty<ModelProfile>(), null).Total == 0 &&
      new TranslationTestRun(cases, TestMode.Single, targets, "removed").Total == 0, "no implicit route when target missing");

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
