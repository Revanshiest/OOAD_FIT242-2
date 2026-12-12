namespace Game.Tests.Server.Workers;

using GameServer.Messaging;
using GameServer.Workers;

public class SecondaryRouterTests
{
    private static readonly DateTimeOffset TestTimestamp = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SecondaryRouter_EncapsulatesGameLookupAndRouting()
    {
        var scheduler = new PriorityRoundRobinScheduler(
            GameWorkerSettings.CreateDefault(),
            new CommandRateLimiter(16, 64),
            new NullGameTerminationObserver());

        var secondaryRouter = new SecondaryRouter(
            scheduler,
            new JsonServerCommandDeserializer(new FixedTimeProvider(TestTimestamp)),
            new DefaultGameFactory(),
            GameWorkerSettings.CreateDefault());

        var msg = new InboundMessage(0, "game-sec", "token", ServerCommandNames.CreateItem,
            """{"itemId":"item1","type":"Ship","position":[1,2],"speed":[3,4]}""");

        var routed = secondaryRouter.RouteMessage(msg);
        Assert.True(routed);

        var recipient = secondaryRouter.FindRecipient("game-sec");
        Assert.NotNull(recipient);
        Assert.IsType<GameServer.Games.Game>(recipient);
        Assert.Single(secondaryRouter.Recipients);

        secondaryRouter.RemoveRecipient("game-sec");
        Assert.Null(secondaryRouter.FindRecipient("game-sec"));
        Assert.Empty(secondaryRouter.Recipients);
    }

    [Fact]
    public void SecondaryRouter_PreventsInstantResurrection_OfEvictedSpammer()
    {
        var scheduler = new PriorityRoundRobinScheduler(
            GameWorkerSettings.CreateDefault(),
            new CommandRateLimiter(16, 64),
            new NullGameTerminationObserver());

        var settings = new GameWorkerSettings(
            commandQuantumPerGameActivation: 1,
            maxQueueLengthPerGame: 2,
            maxActiveGames: 10,
            maxExternalAwaitDuration: TimeSpan.FromMinutes(1),
            rateLimitBucketCapacity: 10,
            rateLimitTokensPerSecond: 10);

        var router = new SecondaryRouter(
            scheduler,
            new JsonServerCommandDeserializer(new FixedTimeProvider(TestTimestamp)),
            new DefaultGameFactory(),
            settings);

        router.RouteMessage(new InboundMessage(0, "spammer-1", "token", ServerCommandNames.Move, """{"itemId":"ship1"}"""));
        router.RouteMessage(new InboundMessage(0, "spammer-1", "token", ServerCommandNames.Move, """{"itemId":"ship1"}"""));

        var accepted3 = router.RouteMessage(new InboundMessage(0, "spammer-1", "token", ServerCommandNames.Move, """{"itemId":"ship1"}"""));
        Assert.False(accepted3);
        Assert.Null(router.FindRecipient("spammer-1"));

        var acceptedNext = router.RouteMessage(new InboundMessage(0, "spammer-1", "token", ServerCommandNames.Move, """{"itemId":"ship1"}"""));
        Assert.False(acceptedNext);
        Assert.Null(router.FindRecipient("spammer-1"));
        Assert.Equal(0, scheduler.RegisteredGameCount);
    }
}
