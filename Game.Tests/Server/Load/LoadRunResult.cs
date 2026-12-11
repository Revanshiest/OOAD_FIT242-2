namespace Game.Tests.Server.Load;

using GameServer.Messaging;
using GameServer.Workers;
using GameServer.Scaling;
using Game = GameServer.Games.Game;

public sealed record LoadRunResult(
    int SentMessages,
    int ProcessedMessages,
    double ElapsedTotalSeconds,
    double ProcessedMessagesPerSecond,
    IReadOnlyList<WorkerStatistics> Workers);
