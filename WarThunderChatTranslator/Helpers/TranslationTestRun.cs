using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace WarThunderChatTranslator.Helpers;

internal enum TestMode { Overall, Single, Compare }
internal sealed record TestCase(string Source, string Criteria);
internal sealed record TestReply(string Translation, string Service, bool Passthrough = false);
internal sealed record TestResult(int Sample, string Model, string Source, string Translation,
    string Criteria, long ElapsedMs, string State, string Service);
internal sealed record TestSummary(string Model, int Success, int Failed, int Passthrough, double? AverageSuccessMs);

internal sealed class TranslationTestRun
{
    internal const string Overall = "整体翻译服务";
    internal const string Success = "成功", Failed = "请求失败", Passthrough = "原文回退";
    internal static string Label(ModelProfile p, int index) =>
        $"#{index + 1} {p.Model}" + (p.Enabled ? "" : "（已关闭）");

    private readonly TestCase[] cases;
    private readonly List<(string Name, ModelProfile Profile)> targets = new();
    private readonly List<TestResult> rows = new();
    internal IReadOnlyList<TestResult> Rows => rows;
    internal int Total => cases.Length * targets.Count;

    internal TranslationTestRun(TestCase[] cases, TestMode mode, IReadOnlyList<ModelProfile> profiles, string selectedId)
    {
        this.cases = cases;
        if (mode == TestMode.Overall)
            targets.Add((Overall, null));
        else
            for (int i = 0; i < profiles.Count; i++)
                if (mode == TestMode.Compare || profiles[i].Id == selectedId)
                    targets.Add((Label(profiles[i], i), profiles[i]));
    }

    internal TestSummary[] Summaries() => rows.GroupBy(row => row.Model).Select(group =>
        new TestSummary(group.Key, group.Count(r => r.State == Success),
            group.Count(r => r.State == Failed), group.Count(r => r.State == Passthrough),
            group.Where(r => r.State == Success).Average(r => (double?)r.ElapsedMs))).ToArray();

    // Keep the input identical across targets and never compete for local GPU capacity.
    internal async Task RunAsync(Func<ModelProfile, Func<string, Task<TestReply>>> create,
        Func<bool> stop, Action<int, string> starting, Action<TestResult> finished)
    {
        var services = new Dictionary<string, Func<string, Task<TestReply>>>();
        for (int sample = 0; sample < cases.Length; sample++)
        {
            var item = cases[sample];
            foreach (var (name, profile) in targets)
            {
                if (stop()) return;
                starting(sample, name);
                string translation, state, service = null;
                var timer = Stopwatch.StartNew();
                try
                {
                    if (!services.TryGetValue(name, out var send))
                        services[name] = send = create(profile);
                    var reply = await send(item.Source);
                    translation = reply.Translation;
                    service = reply.Service;
                    state = reply.Passthrough ? Passthrough : Success;
                }
                catch (Exception ex)
                {
                    // Provider messages may contain request data. Never display/export raw errors.
                    translation = ex.GetBaseException() switch
                    {
                        TimeoutException or OperationCanceledException => "请求超时",
                        ModelsUnavailableException => "服务不可用或冷却中",
                        _ => "请求失败"
                    };
                    state = Failed;
                }

                timer.Stop();
                var row = new TestResult(sample + 1, name, item.Source, translation, item.Criteria,
                    timer.ElapsedMilliseconds, state, service);
                rows.Add(row);
                finished(row);
            }
        }
    }
}
