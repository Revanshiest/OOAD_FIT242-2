using System.Collections.Concurrent;

namespace GameServer.Resharding;

public sealed record GameSnapshot(
    string GameId,
    GameServer.Games.GamePriority Priority,
    IReadOnlyList<GameObjectSnapshot> Items,
    IReadOnlyList<string>? QueuedCommands = null,
    DateTimeOffset? AwaitingSince = null);
