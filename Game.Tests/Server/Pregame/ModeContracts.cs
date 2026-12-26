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
