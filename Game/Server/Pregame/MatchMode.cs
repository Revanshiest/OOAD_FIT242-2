using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Combat;

namespace GameServer.Pregame;

public sealed record TrainingRoster(ImmutableArray<AuthenticatedPlayerContext> Players, ImmutableArray<PlayerId> Bots);
public sealed record ShipPosition(int X, int Y, int Heading);
public sealed record Formation(ImmutableArray<MatchParticipant> Participants, MatchCombatParameters Arena);

public sealed record MatchMode(
    IMatchLaunchRulePolicy Selection,
    IBotController Bots,
    Func<AuthenticatedPlayerContext, DateTimeOffset, TrainingRoster> Training,
    Func<ImmutableArray<MatchParticipant>, int, string> AssignTeam,
    Func<Formation, int, ShipPosition> Position)
{
    public CombatPlan Combat { get; init; } = CombatPlan.Duel();

    public static MatchMode Duel() => new(new DuelMatchmaker(), new SimpleBotController(),
        DuelTraining, (players, index) => players[index].PlayerId.Value, DuelPosition);

    private static TrainingRoster DuelTraining(AuthenticatedPlayerContext player, DateTimeOffset now)
    {
        var id = PlayerId.Parse($"bot-{Guid.NewGuid():N}"[..12]);
        AuthenticatedPlayerContext bot = new(id, SessionId.New(), now.AddHours(1));
        return new([player, bot], [id]);
    }

    private static ShipPosition DuelPosition(Formation formation, int index)
    {
        var arena = formation.Arena;
        var margin = Math.Max(120, arena.ArenaWidth / 6);
        return new(index == 0 ? margin : arena.ArenaWidth - margin, arena.ArenaHeight / 2, index == 0 ? 0 : 180);
    }
}
