using System.Collections.Concurrent;
using System.Text.Json;

namespace GameServer.Workers;

using Game.Commands;
using GameServer.Messaging;
using GameServer.Resharding;
using Game = GameServer.Games.Game;

public sealed record WorkerCycleResult(
    int RoutedMessageCount,
    int RejectedMessageCount,
    int DispatchedCommandCount,
    int FailedCommandCount,
    IReadOnlyList<string> TerminatedGameIds);
