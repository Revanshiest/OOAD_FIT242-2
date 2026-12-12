namespace GameServer.Workers;

using Game = GameServer.Games.Game;

public sealed record ScheduleOutcome(
    int DispatchedCommandCount,
    int FailedCommandCount,
    IReadOnlyList<string> TerminatedGameIds);
