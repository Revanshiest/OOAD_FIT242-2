using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

public sealed class ForfeitMatchCommand(
    IScope scope,
    MatchId matchId,
    string forfeitingPlayerId,
    Action<MatchCompletionEvent>? onMatchCompleted = null, CombatPlan? plan = null) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly string _forfeitingPlayerId = forfeitingPlayerId ?? throw new ArgumentNullException(nameof(forfeitingPlayerId));

    public void Execute()
    {
        if (!_scope.Contains(CombatItemProperties.MatchMetaItemId))
        {
            return;
        }

        IMutableGameItem meta = _scope.GetItem(CombatItemProperties.MatchMetaItemId).RequireMutable();
        if (!string.Equals(CombatVectorMath.ReadStringProperty(meta, CombatItemProperties.MatchStatus, "Active"), "Active", StringComparison.Ordinal))
        {
            return;
        }

        var ships = _scope.ItemIds.Select(_scope.GetItem)
            .Where(item => CombatVectorMath.ReadStringProperty(item, GameItemProperty.DomainType, string.Empty)
                == CombatItemProperties.ShipType).ToImmutableArray();
        (plan ?? CombatPlan.Duel()).Surrender(ships, _forfeitingPlayerId)?.Complete(meta, matchId, onMatchCompleted);
    }
}
