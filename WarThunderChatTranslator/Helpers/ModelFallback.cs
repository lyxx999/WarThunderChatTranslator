using System;
using System.Threading;
using System.Threading.Tasks;

namespace WarThunderChatTranslator.Helpers;

internal sealed class ModelsUnavailableException : Exception
{
    public ModelsUnavailableException() : base("所有模型均不可用或正在冷却。") { }
}

// One instance per immutable ordered configuration. Concurrent chat requests share cooldowns.
internal sealed class ModelFallback
{
    private readonly long[] retryAt;
    private readonly Func<long> now;
    private const long CooldownMs = 30_000;

    internal ModelFallback(int count, Func<long> clock = null)
    {
        retryAt = new long[count];
        now = clock ?? (() => Environment.TickCount64);
    }

    internal async Task<T> RunAsync<T>(Func<int, Task<T>> send, bool probe = false)
    {
        for (int index = 0; index < retryAt.Length; index++)
        {
            var deadline = Volatile.Read(ref retryAt[index]);
            if (!probe && deadline > now()) continue;
            // Only one request tries a recovered provider while other messages continue on backups.
            if (!probe && deadline != 0 &&
                Interlocked.CompareExchange(ref retryAt[index], long.MaxValue, deadline) != deadline)
                continue;
            try
            {
                var result = await send(index);
                Interlocked.Exchange(ref retryAt[index], 0);
                return result;
            }
            catch (ModelsUnavailableException) { throw; }
            catch (Exception)
            {
                Interlocked.Exchange(ref retryAt[index], now() + CooldownMs);
            }
        }
        throw new ModelsUnavailableException();
    }
}
