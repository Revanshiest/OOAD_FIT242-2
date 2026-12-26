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

        return registry.Reserve(command, () => TryLaunch(command, botPlayerIds, explicitRuleSet))
            .Map(match =>
            {
                events.Publish(new PlayersLaunchedIntoMatchEvent(match.MatchId,
                    match.Participants.Select(item => item.PlayerId).ToImmutableArray(), match.RuleSetId, clock.GetUtcNow()));
                return match;
            });
    }

    private PregameResult<MatchRecord> TryLaunch(EnterMatchCommand command, ImmutableArray<PlayerId> bots, GameRuleSet? rules)
    {
        try
        {
            return launcher.CreateAndLaunchMatch(command, bots, rules);
        }
        catch (Exception exception)
        {
            global::Game.OperationFailures.Record("matches.initialize", exception, command.MatchId.ToString());
            return PregameResult<MatchRecord>.Fail(PregameErrorCode.NoWorkersAvailable, "Match launch was not confirmed.");
        }
    }
}
