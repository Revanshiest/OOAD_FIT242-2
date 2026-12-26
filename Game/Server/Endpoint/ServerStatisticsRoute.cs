using System.Net;
using GameServer.Auth.Pregame;
using GameServer.Pregame;
using GameServer.Scaling;
using static GameServer.Endpoint.PregameResponses;

namespace GameServer.Endpoint;

internal sealed class ServerStatisticsRoute(WorkerPool _workerPool, MatchRegistry _matchRegistry, MatchmakingPool _matchmakingPool, TimeProvider _timeProvider)
{
    internal AuthHttpResponse HandleServerStats(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "GET", () =>
        {
            IReadOnlyList<WorkerStatistics> workerStatistics = _workerPool.CollectStatistics();
            return CreateJsonResponse(
                HttpStatusCode.OK,
                new
                {
                    workerCount = workerStatistics.Count,
                    activeMatches = _matchRegistry.GetActiveMatches().Length,
                    totalMatches = _matchRegistry.GetAllMatches().Length,
                    queuedPlayers = _matchmakingPool.TotalQueuedPlayerCount,
                    serverTimeUtc = _timeProvider.GetUtcNow(),
                    workers = workerStatistics.Select(statistics => new
                    {
                        threadId = statistics.ThreadId,
                        gameCount = statistics.GameCount,
                        pendingInputMessages = statistics.PendingInputMessages,
                        totalQueuedCommandCount = statistics.TotalQueuedCommandCount
                    })
                });
        });
}
