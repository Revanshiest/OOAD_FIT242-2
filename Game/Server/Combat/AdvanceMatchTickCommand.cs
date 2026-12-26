using Game.IoC;
using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

public sealed class AdvanceMatchTickCommand(
    IScope scope, MatchId matchId, int pickupSpawnIntervalTicks, int pickupHealAmount,
    Action<MatchCompletionEvent>? onMatchCompleted = null, CombatPlan? plan = null) : ICommand
{
    private readonly CombatPlan _plan = plan ?? CombatPlan.Duel();

    public void Execute()
    {
        if (!scope.Contains(CombatItemProperties.MatchMetaItemId)) return;
        var meta = scope.GetItem(CombatItemProperties.MatchMetaItemId).RequireMutable();
        if (CombatVectorMath.ReadStringProperty(meta, CombatItemProperties.MatchStatus, "Active") != "Active") return;

        int nextTick = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MatchTick, 0) + 1;
        CombatFrame frame = new(scope, meta, nextTick, pickupSpawnIntervalTicks, pickupHealAmount);
        GameRuleRegistrar.Compile(_plan.Steps, frame).Execute();
        meta.SetProperty(CombatItemProperties.MatchTick, nextTick);
        _plan.Victory(frame)?.Complete(meta, matchId, onMatchCompleted);
    }
}
