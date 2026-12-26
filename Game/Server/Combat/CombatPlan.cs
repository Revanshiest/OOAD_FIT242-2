using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

public sealed record MatchOutcome(ImmutableArray<string> Winners, string Reason)
{
    public void Complete(IMutableGameItem meta, MatchId matchId, Action<MatchCompletionEvent>? notify)
    {
        var winner = Winners.Length == 1 ? Winners[0] : null;
        meta.SetProperty(CombatItemProperties.MatchStatus, "Completed");
        meta.SetProperty(CombatItemProperties.WinnerPlayerId, winner ?? string.Empty);
        meta.SetProperty(CombatItemProperties.CompletionReason, Reason);
        var tick = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MatchTick, 0);
        notify?.Invoke(new MatchCompletionEvent(matchId, winner, Reason, tick) { WinnerPlayerIds = Winners });
    }
}

public sealed record CombatPlan(
    ImmutableArray<Func<CombatFrame, ICommand>> Steps,
    Func<CombatFrame, MatchOutcome?> Victory,
    Func<ImmutableArray<IReadOnlyGameItem>, string, MatchOutcome?> Surrender)
{
    public static CombatPlan Duel() => new([
        frame => new AdvanceShips(frame),
        frame => new ResolveMeteoriteCollisions(frame),
        frame => new CollectPickups(frame),
        frame => new AdvanceTorpedoes(frame),
        frame => new SpawnPickup(frame)
    ], DuelResult.Victory, DuelResult.Surrender);
}

internal static class DuelResult
{
    internal static MatchOutcome? Victory(CombatFrame frame)
    {
        if (frame.ShipIds.IsEmpty) return null;
        var ships = frame.ShipIds.Select(frame.Scope.GetItem).ToImmutableArray();
        var alive = ships.Where(ship => Health(ship) > 0).ToImmutableArray();
        if (ships.Length >= 2 && alive.Length <= 1)
        {
            return new(alive.Select(Owner).ToImmutableArray(), alive.IsEmpty ? "Draw" : "ShipDestroyed");
        }

        if (frame.Tick < frame.MaxTicks) return null;
        var best = ships.GroupBy(ship => (Health: Health(ship), Score: Score(ship)))
            .OrderByDescending(group => group.Key).First();
        return best.Count() == 1 ? new([Owner(best.First())], "TimeLimit") : new([], "Draw");
    }

    internal static MatchOutcome? Surrender(ImmutableArray<IReadOnlyGameItem> ships, string player)
    {
        var forfeiting = ships.Where(ship => Owner(ship) == player).ToImmutableArray();
        if (forfeiting.IsEmpty) return null;
        Array.ForEach(forfeiting.ToArray(), ship => ship.RequireMutable().SetProperty(CombatItemProperties.Health, 0));
        return new(ships.Select(Owner).Where(owner => owner != player).Distinct().ToImmutableArray(), "PlayerForfeited");
    }

    private static int Health(IReadOnlyGameItem ship) => CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0);
    private static int Score(IReadOnlyGameItem ship) => CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Score, 0);
    private static string Owner(IReadOnlyGameItem ship) => CombatVectorMath.ReadStringProperty(ship, GameItemProperty.Owner, string.Empty);
}
