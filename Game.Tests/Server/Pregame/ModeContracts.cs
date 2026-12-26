using System.Collections.Immutable;
using Game.IoC;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.IoC;
using GameServer.Pregame;
using GameServer.Workers;
using Moq;

namespace Game.Tests.Server.Pregame;

public sealed class ModeContracts
{
    [Fact]
    public void RegisteredSelectionControlsQueueAndIsConfinedToItsScope()
    {
        using PregameTestHarness harness = new();
        var policy = new Mock<IMatchLaunchRulePolicy>(MockBehavior.Strict);
        policy.Setup(p => p.Evaluate(It.IsAny<GameRuleSetId>(), It.IsAny<IReadOnlyCollection<AuthenticatedPlayerContext>>()))
            .Returns(Option<EnterMatchCommand>.None);
        using (IoCTestScope.Initialize())
        {
            Ioc.Resolve<ICommand>("IoC.Register", RegisterIoCDependencyPregame.LaunchPolicyKey, (object[] _) => policy.Object).Execute();
            var pool = Build(harness);
            EnqueuePlayers(pool);
            Assert.Equal(2, pool.TotalQueuedPlayerCount);
        }
        using (IoCTestScope.Initialize())
        {
            Build(harness);
            var active = Ioc.Resolve<IMatchLaunchRulePolicy>(RegisterIoCDependencyPregame.LaunchPolicyKey);
            Assert.NotSame(policy.Object, active);
            Assert.True(active.Evaluate(new("classic-duel"), [PregameTestHarness.CreatePlayerContext("a_pilot"),
                PregameTestHarness.CreatePlayerContext("b_pilot")]).IsSome);
        }
    }

    [Fact]
    public void CustomLauncherIsUsedBySearchAndLobbyWithoutReplacingTheWorkerPool()
    {
        using PregameTestHarness harness = new();
        using IoCTestScope scope = IoCTestScope.Initialize();
        var launcher = new Mock<IMatchLauncher>();
        launcher.Setup(provider => provider.CreateAndLaunchMatch(It.IsAny<EnterMatchCommand>(),
                It.IsAny<ImmutableArray<PlayerId>>(), It.IsAny<GameRuleSet>()))
            .Returns(PregameResult<MatchRecord>.Fail(PregameErrorCode.NoWorkersAvailable, "unavailable"));
        Ioc.Resolve<ICommand>("IoC.Register", RegisterIoCDependencyPregame.LauncherKey, (object[] _) => launcher.Object).Execute();
        var pool = Build(harness);
        var host = PregameTestHarness.CreatePlayerContext("host_pilot");
        var guest = PregameTestHarness.CreatePlayerContext("other_pilot");
        GameRuleSetId id = new("classic-duel");
        Assert.True(pool.StartSearch(new(host, id)).IsSuccess);
        Assert.True(pool.StartSearch(new(guest, id)).IsFailure);
        var rooms = Ioc.Resolve<PrivateLobbyService>(RegisterIoCDependencyPregame.PrivateLobbyServiceKey);
        var room = rooms.CreateLobby(host, id).Match(value => value, error => throw new InvalidOperationException(error.Message));
        Assert.True(rooms.JoinLobby(guest, room.InviteCode).IsFailure);
        Assert.Equal(2, pool.TotalQueuedPlayerCount);
        launcher.Verify(provider => provider.CreateAndLaunchMatch(It.IsAny<EnterMatchCommand>(),
            It.IsAny<ImmutableArray<PlayerId>>(), It.IsAny<GameRuleSet>()), Times.Exactly(2));
    }

    [Fact]
    public void LobbyWaitsForSelectionInsteadOfAssumingOneGuestIsEnough()
    {
        using PregameTestHarness harness = new();
        using IoCTestScope scope = IoCTestScope.Initialize();
        var policy = new Mock<IMatchLaunchRulePolicy>();
        policy.Setup(p => p.Evaluate(It.IsAny<GameRuleSetId>(), It.IsAny<IReadOnlyCollection<AuthenticatedPlayerContext>>()))
            .Returns(Option<EnterMatchCommand>.None);
        Ioc.Resolve<ICommand>("IoC.Register", RegisterIoCDependencyPregame.LaunchPolicyKey, (object[] _) => policy.Object).Execute();
        Build(harness);
        var rooms = Ioc.Resolve<PrivateLobbyService>(RegisterIoCDependencyPregame.PrivateLobbyServiceKey);
        var host = PregameTestHarness.CreatePlayerContext("host_pilot");
        var room = rooms.CreateLobby(host, new("classic-duel")).Match(value => value,
            error => throw new InvalidOperationException(error.Message));
        var joined = rooms.JoinLobby(PregameTestHarness.CreatePlayerContext("guest_pilot"), room.InviteCode)
            .Match(value => value, error => throw new InvalidOperationException(error.Message));
        Assert.Null(joined.Match);
        Assert.Equal(PrivateLobbyStatus.Open, joined.Lobby.Status);
        Assert.Single(joined.Lobby.Guests);
    }

    private static void EnqueuePlayers(MatchmakingPool pool)
    {
        GameRuleSetId id = new("classic-duel");
        Assert.True(pool.StartSearch(new(PregameTestHarness.CreatePlayerContext("first_pilot"), id)).IsSuccess);
        Assert.True(pool.StartSearch(new(PregameTestHarness.CreatePlayerContext("other_pilot"), id)).IsSuccess);
    }

    private static MatchmakingPool Build(PregameTestHarness harness)
    {
        new RegisterIoCDependencyPregame(harness.AuthModule.PregameEntryGateway, harness.WorkerPool,
            harness.PrimaryRouter, new JsonServerCommandDeserializer(harness.TimeProvider), harness.Configuration, harness.EventBus, harness.TimeProvider).Execute();
        return Ioc.Resolve<MatchmakingPool>(RegisterIoCDependencyPregame.PoolKey);
    }
}
