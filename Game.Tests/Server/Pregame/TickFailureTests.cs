using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Pregame;
using Moq;

namespace Game.Tests.Server.Pregame;

public sealed class TickFailureTests
{
    [Fact]
    public void BotFailureInOneMatchDoesNotPreventTheNextMatchFromAdvancing()
    {
        using PregameTestHarness harness = new();
        var pool = harness.MatchmakingPool;
        GameRuleSetId id = new("classic-duel");
        Assert.True(pool.StartBotTrainingMatch(PregameTestHarness.CreatePlayerContext("tester"), id).IsSuccess);
        Assert.True(pool.StartSearch(new(PregameTestHarness.CreatePlayerContext("alpha"), id)).IsSuccess);
        Assert.True(pool.StartSearch(new(PregameTestHarness.CreatePlayerContext("bravo"), id)).IsSuccess);
        var bot = new Mock<IBotController>();
        bot.Setup(b => b.ComputeCommands(It.IsAny<IReadOnlyGameScope>(), It.IsAny<PlayerId>(),
            It.IsAny<string>(), It.IsAny<MatchId>(), It.IsAny<int>())).Throws(new ApplicationException());
        using MatchTickCoordinator coordinator = new(harness.MatchRegistry, pool, harness.MatchCreationPort,
            harness.PrimaryRouter, bot.Object, harness.Configuration, harness.TimeProvider);

        Assert.Equal(1, coordinator.ExecuteSingleTick());
    }
}
