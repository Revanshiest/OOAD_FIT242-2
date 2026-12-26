using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class ReservedMatchLauncher(IMatchLauncher launcher, MatchRegistry registry,
    IAuthDomainEventPublisher events, TimeProvider clock) : IMatchLauncher
{
    public PregameResult<MatchRecord> CreateAndLaunchMatch(EnterMatchCommand command,
        ImmutableArray<PlayerId> botPlayerIds, GameRuleSet? explicitRuleSet = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        return registry.Reserve(command, () => launcher.CreateAndLaunchMatch(command, botPlayerIds, explicitRuleSet))
            .Map(match =>
            {
                events.Publish(new PlayersLaunchedIntoMatchEvent(match.MatchId,
                    match.Participants.Select(item => item.PlayerId).ToImmutableArray(), match.RuleSetId, clock.GetUtcNow()));
                return match;
            });
    }
}
