using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Pregame;
using Moq;

namespace Game.Tests.Server.Pregame;

public sealed class LaunchFailureContracts
{
    [Fact]
    public void UnknownLauncherFailureReleasesTheLobbyAndAllParticipantsForRetry()
    {
        using PregameTestHarness harness = new();
        var provider = new Mock<IMatchLauncher>();
        provider.Setup(launcher => launcher.CreateAndLaunchMatch(It.IsAny<EnterMatchCommand>(),
            It.IsAny<ImmutableArray<PlayerId>>(), It.IsAny<GameRuleSet>())).Throws(new ApplicationException("private"));
        ReservedMatchLauncher launcher = new(provider.Object, harness.MatchRegistry, harness.EventBus, harness.TimeProvider);
        PrivateLobbyService rooms = new(harness.MatchmakingPool, launcher, harness.RuleCatalog,
            harness.Configuration, harness.EventBus, harness.TimeProvider);
        var host = PregameTestHarness.CreatePlayerContext("first_pilot");
        var guest = PregameTestHarness.CreatePlayerContext("other_pilot");
        var room = rooms.CreateLobby(host, new("classic-duel")).Match(value => value,
            error => throw new InvalidOperationException(error.Message));

        var failure = rooms.JoinLobby(guest, room.InviteCode).Match(_ => throw new InvalidOperationException(), error => error);
        Assert.DoesNotContain("private", failure.Message);
        Assert.Equal(PrivateLobbyStatus.Open, rooms.GetLobby(room.InviteCode).Match(value => value.Status,
            () => throw new InvalidOperationException()));
        Assert.True(harness.MatchmakingPool.StartBotTrainingMatch(host, room.RuleSetId).IsSuccess);
        Assert.True(harness.MatchmakingPool.StartBotTrainingMatch(guest, room.RuleSetId).IsSuccess);
    }

    [Fact]
    public void TimedOutInitializationIsNotExecutedWhenTheWorkerResumes()
    {
        MatchInitialization gate = new(TimeSpan.Zero);
        var command = new Mock<ICommand>(MockBehavior.Strict);
        var id = MatchId.New();
        var pending = gate.Confirm(id, command.Object);
        Assert.Null(gate.Dispatch(id, () => new(0, true)));
        pending.Execute();
        command.VerifyNoOtherCalls();
    }

    [Fact]
    public void RejectedDispatchCannotCreateAnActiveMatch()
    {
        MatchInitialization gate = new(TimeSpan.FromSeconds(1));
        Assert.Null(gate.Dispatch(MatchId.New(), () => new(0, false)));
    }
}
