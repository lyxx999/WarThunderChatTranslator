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

        public static void UpdateHttpClient()
        {
            string networkProxyMode = ApplicationConfig.GetSettings("NetworkProxyMode");
            string proxyAddress = ApplicationConfig.GetSettings("ProxyAddress");
            string proxyAccount = ApplicationConfig.GetSettings("ProxyAccount");
            string proxyPassword = ApplicationConfig.GetSettings("ProxyPassword");

            switch (networkProxyMode)
            {
                case "System":
                    client = new HttpClient(new HttpClientHandler
                    {
                        UseProxy = true
                    });
                    logger.Info("更新代理配置，使用系统代理");
                    break;
                case "Custom":
                    try
                    {
                        WebProxy webProxy;
                        if (String.IsNullOrEmpty(proxyAccount) || String.IsNullOrEmpty(proxyPassword))
                        {
                            webProxy = new WebProxy(proxyAddress);
                            logger.Info($"更新代理配置，使用自定义无密码代理 {proxyAddress}");
                        }
                        else
                        {
                            webProxy = new WebProxy(proxyAddress)
                            {
                                Credentials = new NetworkCredential(proxyAccount, proxyPassword)
                            };
                            logger.Info($"更新代理配置，使用自定义代理 {proxyAddress} || {proxyAccount} || {proxyPassword}");
                        }
                        client = new HttpClient(new HttpClientHandler
                        {
                            Proxy = webProxy,
                            UseProxy = true
                        });
                    }
                    catch (Exception)
                    {
                        logger.Info($"用户选择了自定义代理，但配置无效，改为使用系统代理");
                        client = new HttpClient(new HttpClientHandler
                        {
                            UseProxy = true
                        });
                        return;
                    }
                    break;
                case "Default":
                default:
                    client = new HttpClient(new HttpClientHandler
                    {
                        Proxy = null,
                        UseProxy = false
                    });
                    logger.Info("更新代理配置，不使用代理");
                    break;
            }

            UpdateTranslator();
        }

        internal record RequestStatus(string State, long Milliseconds, DateTime Time);
        internal static volatile RequestStatus Latest;

        public static bool Configured => translator != null;
        public static string ModelLabel { get; private set; }

        public static void UpdateTranslator()
        {
            string api = ApplicationConfig.GetSettings("TranslateAPI");
            translator = null;
            ModelLabel = api;
            Latest = null;
            if (api == "CustomAI")
            {
                var prompt = ApplicationConfig.GetSettings("CustomAI_SystemPrompt") ?? "";
                var lexicon = ApplicationConfig.GetSettings("OfflineDictionary") == "off" ? null : Dictionary;
                if (ModelProfile.Enabled)
                {
                    var profiles = ModelProfile.Active();
                    if (profiles.Length == 0) { ModelLabel = "降级列表为空"; return; }
                    var models = profiles.Select((p, i) => new CustomAITranslator(client, p.BaseUrl,
                        ApplicationConfig.GetSettings("AI_Key_" + p.Id), p.Model, p.Endpoint, prompt, lexicon,
                        timeoutSeconds: 5, priority: i + 1)).ToArray();
                    var fallback = new ModelFallback(models.Length);
                    ModelLabel = string.Join(" → ", profiles.Select(p => p.Model));
                    TranslateRequest route = null;
                    route = (text, language, probe) => fallback.RunAsync(i =>
                    {
                        // A configuration change must not send outstanding messages to a removed backup.
                        if (route != translator) throw new ModelsUnavailableException();
                        return models[i].TranslateAsync(text, language, null);
                    }, probe);
                    translator = route;
                    return;
                }

                var url = ApplicationConfig.GetSettings("CustomAI_BaseUrl");
                var model = ApplicationConfig.GetSettings("CustomAI_Model");
                ModelLabel = model;
                if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(model)) return;
                var single = new CustomAITranslator(client, url, ApplicationConfig.GetSettings("CustomAI_ApiKey"),
                    model, ApplicationConfig.GetSettings("CustomAI_Endpoint"), prompt, lexicon);
                translator = (text, language, _) => single.TranslateAsync(text, language, null);
                return;
            }

            ITranslator service = api switch
            {
                "Microsoft" => new MicrosoftTranslator(client),
                "Yandex" => new YandexTranslator(client),
                "Bing" => new BingTranslator(client),
                "Google" => new GoogleTranslator2(client),
                _ => null
            };
            if (service == null) return;
            var aggregate = new AggregateTranslator(new ITranslator[] { service });
            translator = async (text, language, _) => await aggregate.TranslateAsync(text, language);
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
