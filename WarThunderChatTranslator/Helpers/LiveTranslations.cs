using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using WarThunderChatTranslator.Entities;

namespace WarThunderChatTranslator.Helpers
{
    // Raw text is always usable, even offline.
    internal sealed class LiveTranslations
    {
        private readonly record struct Key(int Id, int Time, string Sender, string Text, string Language);
        private sealed class Session
        {
            internal readonly ConcurrentDictionary<Key, Lazy<Task<string>>> Requests = new();
            internal readonly ConcurrentQueue<Key> Order = new();
        }

        private Session session = new();
        private readonly SemaphoreSlim slots = new(2);
        private readonly Func<string, Task<string>> translate;

        internal LiveTranslations(Func<string, Task<string>> translate) => this.translate = translate;
        internal void Reset() => Interlocked.Exchange(ref session, new Session());

        // Never discard a line. Leave mixed languages, radio calls and ambiguous abbreviations to the translator.
        internal static bool NeedsTranslation(string source, string language)
        {
            if (string.IsNullOrWhiteSpace(source)) return false;
            string rest = Regex.Replace(source, @"(?<![\p{L}\p{N}_])[A-Ka-k]{1,2}[1-9][0-9]?(?![\p{L}\p{N}_])", "");
            if (!rest.Any(char.IsLetter)) return false;
            if (language is not ("zh" or "zh-CN" or "zh-Hans")) return true;
            rest = Regex.Replace(rest, @"[A-Da-d](?=点|區|区|旗)", "");
            return rest.Any(c => char.IsLetter(c) && (c < '\u3400' || c > '\u9fff'));
        }

        internal Task<string> Request(ChatMessage m, string language)
        {
            var batch = Volatile.Read(ref session);
            var key = new Key(m.Id, m.Time, m.Sender, m.Msg, language);
            var entry = batch.Requests.GetOrAdd(key, k => new Lazy<Task<string>>(() =>
            {
                batch.Order.Enqueue(k);
                while (batch.Requests.Count > 2048 && batch.Order.TryDequeue(out var old))
                    batch.Requests.TryRemove(old, out _);
                if (!NeedsTranslation(k.Text, k.Language)) return Task.FromResult(k.Text);
                return Task.Run(() => RunAsync(batch, k.Text));
            }));
            return entry.Value;
        }

        private async Task<string> RunAsync(Session batch, string text)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt > 0) await Task.Delay(900);
                await slots.WaitAsync();
                try
                {
                    if (batch != Volatile.Read(ref session)) return text;
                    string result = await translate(text);
                    if (!string.IsNullOrWhiteSpace(result)) return result;
                }
                catch (ModelsUnavailableException) { return text; }
                catch (Exception) { /* Leave the source visible, then retry once outside the semaphore. */ }
                finally { slots.Release(); }
            }
            return text;
        }
    }
}
