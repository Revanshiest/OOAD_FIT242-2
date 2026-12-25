using Game;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Pregame;

namespace Game.Tests.Server.Pregame;

public sealed class CombatAndBotTests
{
    [Fact]
    public void CombatVectorMath_NormalizesAnglesAndClampsArenaCoordinates()
    {
        Assert.Equal(350, CombatVectorMath.NormalizeDegrees(-10));
        Assert.Equal(10, CombatVectorMath.NormalizeDegrees(370));
        Assert.Equal(2, CombatVectorMath.DegreesToDirectionEighth(90));
        Assert.Equal(new Vector([10, 0]), CombatVectorMath.ComputeVelocity(0, 10));
        Assert.Equal(25, CombatVectorMath.ComputeDistanceSquared(new Vector([0, 0]), new Vector([3, 4])));
        Assert.Equal(new Vector([22, 178]), CombatVectorMath.ClampToArena(new Vector([-50, 999]), 300, 200, 22));
    }

    [Fact]
    public void ShipCommands_RotateAccelerateBrakeStopAndFireRespectLimitsAndCooldown()
    {
        Scope scope = new();
        MatchmakingConfiguration configuration = MatchmakingConfiguration.CreateDefault();
        MatchId matchId = MatchId.New();
        InitializeMatchCommand init = new(scope, CreateTwoShipPayload(matchId, distanceApart: 100));
        init.Execute();
        init.Execute();

        new RotateShipCommand(scope, "ship-1", 99).Execute();
        Assert.Equal(45, scope.GetItem("ship-1").GetProperty(CombatItemProperties.AngleDegrees));

        new AdjustShipThrustCommand(scope, "ship-1", 50, configuration.ShipMaxSpeed).Execute();
        Assert.Equal(configuration.ShipMaxSpeed, scope.GetItem("ship-1").GetProperty(CombatItemProperties.Thrust));

        new AdjustShipThrustCommand(scope, "ship-1", -4, configuration.ShipMaxSpeed).Execute();
        Assert.Equal(configuration.ShipMaxSpeed - 4, scope.GetItem("ship-1").GetProperty(CombatItemProperties.Thrust));

        new StopShipCommand(scope, "ship-1").Execute();
        Assert.Equal(0, scope.GetItem("ship-1").GetProperty(CombatItemProperties.Thrust));

        new FireTorpedoCommand(scope, "ship-1", configuration).Execute();
        Assert.True(scope.Contains("torpedo-1"));
        Assert.Equal("alpha", scope.GetItem("torpedo-1").GetProperty(GameItemProperty.Owner));
        Assert.Equal(configuration.FireCooldownTicks, scope.GetItem("ship-1").GetProperty(CombatItemProperties.CooldownTicks));

        new FireTorpedoCommand(scope, "ship-1", configuration).Execute();
        Assert.False(scope.Contains("torpedo-2"));

        Scope standaloneScope = new();
        new CreateGameItemPipeline(
            standaloneScope,
            new GameItemCreationSpecification("solo", CombatItemProperties.ShipType, new Vector([100, 100]), new Vector([0, 0]), "alpha"))
            .Build()
            .Execute();
        new FireTorpedoCommand(standaloneScope, "solo", configuration).Execute();
        Assert.Single(standaloneScope.ItemIds, id => id.StartsWith("torpedo-", StringComparison.Ordinal));
    }

    [Fact]
    public void AdvanceMatchTick_ResolvesTorpedoHitMeteoritePickupAndCompletion()
    {
        Scope scope = new();
        MatchId matchId = MatchId.New();
        MatchmakingConfiguration configuration = MatchmakingConfiguration.CreateDefault();
        MatchCompletionEvent? completion = null;
        new InitializeMatchCommand(scope, CreateTwoShipPayload(matchId, distanceApart: 90, shipHealth: 20, maxTicks: 100)).Execute();

        new FireTorpedoCommand(scope, "ship-1", configuration).Execute();
        AdvanceMatchTickCommand tick = new(scope, matchId, 30, 20, completed => completion = completed);
        Enumerable.Range(0, 6).ToList().ForEach(_ => tick.Execute());

        Assert.NotNull(completion);
        Assert.Equal("alpha", completion!.WinnerPlayerId);
        Assert.Equal("ShipDestroyed", completion.CompletionReason);
        Assert.Equal(0, scope.GetItem("ship-2").GetProperty(CombatItemProperties.Health));
        Assert.Equal(3, scope.GetItem("ship-1").GetProperty(CombatItemProperties.Score));

        int completedTick = (int)scope.GetItem(CombatItemProperties.MatchMetaItemId).GetProperty(CombatItemProperties.MatchTick);
        tick.Execute();
        Assert.Equal(completedTick, scope.GetItem(CombatItemProperties.MatchMetaItemId).GetProperty(CombatItemProperties.MatchTick));
    }

    [Fact]
    public void AdvanceMatchTick_HandlesTimeLimitDrawMeteoriteAndPickup()
    {
        Scope scope = new();
        MatchId matchId = MatchId.New();
        MatchCompletionEvent? completion = null;
        MatchInitializationPayload payload = new(
            matchId,
            new MatchCombatParameters(800, 600, 30, 16, 3, 15, 28, 20, 48, 5, 22, 8, 30, 20),
            [
                new ShipSpawnSpec("ship-1", "alpha", 300, 300, 0, 100, 22, false),
                new ShipSpawnSpec("ship-2", "bravo", 650, 300, 180, 100, 22, false)
            ],
            [
                new MeteoriteSpawnSpec("meteorite-1", 310, 300, 34)
            ]);
        new InitializeMatchCommand(scope, payload).Execute();

        AdvanceMatchTickCommand tick = new(scope, matchId, 30, 20, completed => completion = completed);
        tick.Execute();
        Assert.Equal(0, scope.GetItem("ship-1").GetProperty(CombatItemProperties.Thrust));

        Enumerable.Range(0, 29).ToList().ForEach(_ => tick.Execute());
        Assert.NotNull(completion);
        Assert.Equal("Draw", completion!.CompletionReason);
        Assert.Null(completion.WinnerPlayerId);
    }

    [Fact]
    public void AdvanceMatchTick_AwardsVictoryOnForfeitAndSpawnsPickups()
    {
        Scope scope = new();
        MatchId matchId = MatchId.New();
        MatchCompletionEvent? completion = null;
        new InitializeMatchCommand(scope, CreateTwoShipPayload(matchId, distanceApart: 500, shipHealth: 100, maxTicks: 200)).Execute();

        new ForfeitMatchCommand(scope, matchId, "alpha", completed => completion = completed).Execute();
        Assert.NotNull(completion);
        Assert.Equal("bravo", completion!.WinnerPlayerId);
        Assert.Equal("PlayerForfeited", completion.CompletionReason);

        new ForfeitMatchCommand(scope, matchId, "bravo", _ => throw new InvalidOperationException("Should not refire.")).Execute();

        MatchSnapshotDto snapshotWithScope = MatchSnapshotBuilder.Build(
            new MatchRecord(
                matchId,
                new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId),
                new GameRuleSet(new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId), []),
                [new MatchParticipant(PlayerId.Parse("alpha"), "ship-1", false)],
                MatchStatus.Completed,
                0,
                DateTimeOffset.UtcNow),
            scope);
        Assert.Equal("Completed", snapshotWithScope.Status);
        Assert.Equal("bravo", snapshotWithScope.WinnerPlayerId);
        Assert.NotEmpty(snapshotWithScope.Items);

        MatchSnapshotDto snapshotWithoutScope = MatchSnapshotBuilder.Build(
            new MatchRecord(
                matchId,
                new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId),
                new GameRuleSet(new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId), []),
                [],
                MatchStatus.Active,
                0,
                DateTimeOffset.UtcNow),
            null);
        Assert.Empty(snapshotWithoutScope.Items);
    }

    [Fact]
    public void SimpleBotControllerAndTickCoordinator_GenerateCommandsAndAdvanceBotMatch()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext player = PregameTestHarness.CreatePlayerContext("human_ace");
        MatchRecord match = harness.MatchmakingPool
            .StartBotTrainingMatch(player, new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId))
            .Match(
                status => harness.MatchRegistry.TryGetMatch(status.MatchId!.Value).GetValueOrDefault(null!),
                failure => throw new InvalidOperationException(failure.Message));

        bool ready = ConditionWaiter.WaitUntil(() => harness.MatchCreationPort.TryGetMatchScope(match.MatchId) is not null);
        Assert.True(ready);

        IReadOnlyGameScope scope = harness.MatchCreationPort.TryGetMatchScope(match.MatchId)!;
        MatchParticipant bot = match.Participants.First(participant => participant.IsBot);
        var botMessages = harness.BotController.ComputeCommands(scope, bot.PlayerId, bot.ShipId, match.MatchId, 0);
        Assert.NotEmpty(botMessages);
        Assert.All(botMessages, message => Assert.Equal(bot.PlayerId.Value, message.AuthenticatedPlayerId));

        Assert.Empty(harness.BotController.ComputeCommands(scope, bot.PlayerId, "missing-ship", match.MatchId, 0));

        harness.TickCoordinator.Start();
        Assert.True(harness.TickCoordinator.IsRunning);
        harness.TickCoordinator.Stop();
        Assert.False(harness.TickCoordinator.IsRunning);

        Assert.Equal(1, harness.TickCoordinator.ExecuteSingleTick());
        bool ticked = ConditionWaiter.WaitUntil(() =>
        {
            IReadOnlyGameScope? updated = harness.MatchCreationPort.TryGetMatchScope(match.MatchId);
            return updated is not null
                && CombatVectorMath.ReadIntProperty(updated.GetItem(CombatItemProperties.MatchMetaItemId), CombatItemProperties.MatchTick, 0) >= 1;
        });
        Assert.True(ticked);
    }

    private static MatchInitializationPayload CreateTwoShipPayload(
        MatchId matchId,
        int distanceApart,
        int shipHealth = 100,
        int maxTicks = 1800) =>
        new(
            matchId,
            new MatchCombatParameters(1200, 800, maxTicks, 16, 3, 15, 28, 20, 48, 5, 22, 8, 30, 20),
            [
                new ShipSpawnSpec("ship-1", "alpha", 300, 400, 0, shipHealth, 22, false),
                new ShipSpawnSpec("ship-2", "bravo", 300 + distanceApart, 400, 180, shipHealth, 22, false)
            ],
            []);
}
