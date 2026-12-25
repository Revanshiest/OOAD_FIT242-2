using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class PairMatchLaunchRulePolicy : IMatchLaunchRulePolicy
{
    public Option<EnterMatchCommand> Evaluate(
        GameRuleSetId ruleSetId,
        IReadOnlyCollection<AuthenticatedPlayerContext> queuedPlayers)
    {
        ArgumentNullException.ThrowIfNull(queuedPlayers);

        ImmutableArray<AuthenticatedPlayerContext> distinctPlayers = queuedPlayers
            .DistinctBy(player => player.PlayerId)
            .Take(2)
            .ToImmutableArray();

        return distinctPlayers.Length == 2
            ? Option<EnterMatchCommand>.Some(new EnterMatchCommand(MatchId.New(), distinctPlayers, ruleSetId))
            : Option<EnterMatchCommand>.None;
    }
}
