using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WarThunderChatTranslator.Entities;

namespace WarThunderChatTranslator.Helpers;

// Deterministic responses for the real poller without a running game.
internal static class ChatService
{
    public const string NavalKind = "naval";
    public static bool? Spawned;
    public static int Count;
    public static Task<bool?> ProbeSelfSpawnedAsync() => Task.FromResult<bool?>(Spawned);
    public static Task<bool?> ProbeMatchStateAsync() => Task.FromResult<bool?>(true);
    public static Task<string> ProbeVehicleKindAsync() => Task.FromResult("tank");
    public static Task<List<ChatMessage>> FetchRawAsync(int lastId) =>
        Task.FromResult(Enumerable.Range(1, Count).Select(i =>
            new ChatMessage { Id = i, Time = i, Sender = "Test", Msg = "cover me" }).ToList());
}
