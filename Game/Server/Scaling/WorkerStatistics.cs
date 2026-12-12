namespace GameServer.Scaling;

using System.Collections.Concurrent;
using GameServer.Games;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Workers;

public sealed record WorkerStatistics(
    int ThreadId,
    int GameCount,
    int PendingInputMessages,
    int TotalQueuedCommandCount);
