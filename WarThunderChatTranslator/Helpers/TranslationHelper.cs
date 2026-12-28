using GTranslate;
using GTranslate.Results;
using GTranslate.Translators;
using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using WarThunderChatTranslator.Configurations;
using WarThunderChatTranslator.Pages;

namespace WarThunderChatTranslator.Helpers
{
    public static class TranslationHelper
    {
        static NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private delegate Task<ITranslationResult> TranslateRequest(string text, string language, bool probe);
        private static volatile TranslateRequest translator;
        static HttpClient client;
        private static readonly Lazy<OfflineLexicon> dictionary = new(() => new OfflineLexicon(
            System.IO.Path.Combine(AppContext.BaseDirectory, "Dictionaries"),
            System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "Dictionaries")));
        public static OfflineLexicon Dictionary => dictionary.Value;
        public static void init() {
            UpdateHttpClient();
        }

        // GTranslate providers can set BaseAddress and request headers during construction.
        // Keep a dedicated client per provider, and recreate the pool when proxy settings change.
        private static readonly Dictionary<(string, bool), Lazy<AggregateTranslator>> builtIns = new();

        public static void UpdateHttpClient()
        {
            builtIns.Clear();
            client = NewClient();
            UpdateTranslator();
        }

        private static HttpClient NewClient()
        {
            var mode = ApplicationConfig.GetSettings("NetworkProxyMode");
            var handler = new HttpClientHandler { UseProxy = mode is "System" or "Custom" };
            if (mode == "Custom")
            {
                try
                {
                    var proxy = new WebProxy(ApplicationConfig.GetSettings("ProxyAddress"));
                    var account = ApplicationConfig.GetSettings("ProxyAccount");
                    var password = ApplicationConfig.GetSettings("ProxyPassword");
                    if (!string.IsNullOrEmpty(account) && !string.IsNullOrEmpty(password))
                        proxy.Credentials = new NetworkCredential(account, password);
                    handler.Proxy = proxy;
                }
                catch (Exception)
                {
                    logger.Warn("代理配置无效，改为使用系统代理");
                }
            }
            return new HttpClient(handler);
        }

        internal record RequestStatus(string State, long Milliseconds, DateTime Time);
        internal static volatile RequestStatus Latest;

        public static bool Configured => translator != null;
        public static string ModelLabel { get; private set; }

        public static void UpdateTranslator()
        {
            string api = ApplicationConfig.GetSettings("TranslateAPI");
            translator = null;
            Latest = null;
            var profiles = api == "CustomAI" ? ModelProfile.Load().Where(p => p.Enabled).ToArray() : null;
            ModelLabel = profiles == null ? api : profiles.Length == 0 ? "未启用模型"
                : string.Join(" → ", profiles.Select(p => p.Model));
            if (profiles?.Length == 0) return;

            TranslateRequest route = null;
            route = CreateRoute(api, profiles, () => route == translator);
            translator = route;
        }

        // Each test run gets its own fallback cooldowns. Live translations keep their route and status.
        private static TranslateRequest CreateRoute(string api, ModelProfile[] profiles, Func<bool> active)
        {
            if (api != "CustomAI")
            {
                var service = BuiltIn(api, false).Value;
                return async (text, language, _) => await service.TranslateAsync(text, language);
            }

            var models = profiles.Select((p, i) =>
                CreateService(p, profiles.Length == 1 ? 0 : i + 1)).ToArray();
            if (models.Length == 1)
                return (text, language, _) => models[0](text, language);

            var fallback = new ModelFallback(models.Length);
            return (text, language, probe) => fallback.RunAsync(async i =>
            {
                if (!active()) throw new ModelsUnavailableException();
                var response = await models[i](text, language);
                if (string.IsNullOrWhiteSpace(response.Translation) || TargetScriptMissing(text, response.Translation, language))
                    throw new InvalidOperationException("译文语种与目标语言不符。");
                return response;
            }, probe);
        }

        internal static Func<string, Task<TestReply>> CreateTestService(ModelProfile profile, string language, Func<bool> active)
        {
            TranslateRequest request;
            bool limitBuiltIn;
            if (profile == null)
            {
                var api = ApplicationConfig.GetSettings("TranslateAPI");
                var enabled = api == "CustomAI" ? ModelProfile.Load().Where(p => p.Enabled).ToArray() : null;
                if (enabled?.Length == 0) throw new ModelsUnavailableException();
                request = CreateRoute(api, enabled, active);
                limitBuiltIn = enabled == null || (enabled.Length == 1 && enabled[0].IsBuiltIn);
            }
            else
            {
                // Direct tests are independent of the active API and never try another model.
                var send = CreateService(profile, 0);
                request = (text, target, _) => send(text, target);
                limitBuiltIn = profile.IsBuiltIn;
            }

            return async text =>
            {
                var pending = request(text, language, false);
                var result = limitBuiltIn ? await pending.WaitAsync(TimeSpan.FromSeconds(15)) : await pending;
                if (string.IsNullOrWhiteSpace(result.Translation))
                    throw new InvalidOperationException("空译文");
                var passthrough = TargetScriptMissing(text, result.Translation, language);
                return new TestReply(passthrough ? text : result.Translation, result.Service, passthrough);
            };
        }

        private static Lazy<AggregateTranslator> BuiltIn(string provider, bool chained)
        {
            if (!builtIns.TryGetValue((provider, chained), out var service))
            {
                service = new Lazy<AggregateTranslator>(() => CreateBuiltIn(provider, chained));
                builtIns.Add((provider, chained), service);
            }
            return service;
        }

        private static AggregateTranslator CreateBuiltIn(string provider, bool chained)
        {
            var http = NewClient();
            if (chained) http.Timeout = TimeSpan.FromSeconds(5);
            ITranslator service = provider switch
            {
                "Microsoft" => new MicrosoftTranslator(http),
                "Yandex" => new YandexTranslator(http),
                "Bing" => new BingTranslator(http),
                "Google" => new GoogleTranslator2(http),
                _ => throw new ArgumentException("不支持的翻译服务。")
            };
            return new AggregateTranslator(new[] { service });
        }

        private static Func<string, string, Task<ITranslationResult>> CreateService(ModelProfile profile, int priority)
        {
            if (!profile.IsBuiltIn)
            {
                var ai = new CustomAITranslator(client, profile.BaseUrl, profile.Key, profile.Model, profile.Endpoint,
                    ApplicationConfig.GetSettings("CustomAI_SystemPrompt") ?? "",
                    ApplicationConfig.GetSettings("OfflineDictionary") == "off" ? null : Dictionary,
                    timeoutSeconds: priority == 0 ? 15 : 5, priority: priority);
                return (text, language) => ai.TranslateAsync(text, language, null);
            }

            // Initialize only if the request reaches this provider. No AI settings go to built-in services.
            var service = BuiltIn(profile.Provider, priority > 0);
            var label = priority == 0 ? profile.Model : $"#{priority} {profile.Model}";
            return async (text, language) =>
            {
                var request = service.Value.TranslateAsync(text, language);
                ITranslationResult result = priority == 0 ? await request
                    : await request.WaitAsync(TimeSpan.FromSeconds(5));
                return new ServiceResult(result, label);
            };
        }

        private sealed class ServiceResult : ITranslationResult
        {
            private readonly ITranslationResult result;
            public string Service { get; }
            public string Source => result.Source;
            public string Translation => result.Translation;
            public ILanguage SourceLanguage => result.SourceLanguage;
            public ILanguage TargetLanguage => result.TargetLanguage;
            internal ServiceResult(ITranslationResult result, string service)
            {
                this.result = result;
                Service = service;
            }
        }

        public static async Task<ITranslationResult> TranslateAsync(string text, bool probe = false)
        {
            string toLanguage = ApplicationConfig.GetSettings("TargetLanguage");
            var current = translator ?? throw new InvalidOperationException("请先配置翻译接口。");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            ITranslationResult result;
            try
            {
                result = await current(text, toLanguage, probe);
            }
            catch (Exception ex)
            {
                if (current == translator) Latest = new(ex is ModelsUnavailableException ? "列表全部不可用或冷却中" : "请求失败", timer.ElapsedMilliseconds, DateTime.Now);
                throw;
            }

            bool fallback = TargetScriptMissing(text, result.Translation, toLanguage);
            if (current == translator)
                Latest = new((fallback ? "原文回退" : "请求成功") + " · " + result.Service, timer.ElapsedMilliseconds, DateTime.Now);

            if (fallback)
            {
                logger.Warn($"译文语种与目标语言({toLanguage})不符，回退原文：{text} => {result.Translation}");
                return new PassthroughResult(text);
            }

            return result;
        }

        /// <summary>
        /// 语种兜底：原文里已经有目标语种的字符，译文却一个都没有 → 判定模型换了语种，丢弃译文。
        /// 混合消息不受影响（「注意 enemy 位置」→「注意敌人位置」仍保留译文）。
        /// 只校验非拉丁语种：模型跑偏时默认倒向英文，拉丁语系目标语言不会出现这种翻转，
        /// 强行校验反而会误伤（例如原文含 "GG" 而译文是西里尔字母）。
        /// </summary>
        private static bool TargetScriptMissing(string source, string translation, string targetLanguage)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(translation))
            {
                return false;
            }

            Func<char, bool> isTargetScript = TargetScriptOf(targetLanguage);
            if (isTargetScript == null)
            {
                return false;
            }

            return source.Any(isTargetScript) && !translation.Any(isTargetScript);
        }

        private static Func<char, bool> TargetScriptOf(string targetLanguage)
        {
            switch (((targetLanguage ?? string.Empty).Trim().ToLowerInvariant()).Split('-')[0])
            {
                case "zh": return IsHan;
                case "ja": return c => IsHan(c) || IsKana(c);
                case "ko": return IsHangul;
                case "ru":
                case "uk":
                case "be":
                case "sr":
                case "bg":
                case "mk": return IsCyrillic;
                default: return null;
            }
        }

        private static bool IsHan(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF) || (c >= 0xF900 && c <= 0xFAFF);
        }

        private static bool IsKana(char c) => c >= 0x3040 && c <= 0x30FF;

        private static bool IsHangul(char c) => c >= 0xAC00 && c <= 0xD7A3;

        private static bool IsCyrillic(char c) => c >= 0x0400 && c <= 0x04FF;

        private sealed class PassthroughResult : ITranslationResult
        {
            public string Translation { get; }
            public string Source { get; }
            public string Service { get; } = "原文回退";
            public ILanguage SourceLanguage { get; }
            public ILanguage TargetLanguage { get; }

            public PassthroughResult(string source)
            {
                Source = source;
                Translation = source;
            }
        }
    }
}
