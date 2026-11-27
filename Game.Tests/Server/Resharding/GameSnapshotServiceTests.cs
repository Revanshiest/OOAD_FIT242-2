namespace Game.Tests.Server.Resharding;

using Game;
using Game.Commands;
using GameServer.Games;
using GameServer.Resharding;
using Game = GameServer.Games.Game;

public class GameSnapshotServiceTests
{
    [Fact]
    public void SnapshotRoundTrip_UsesTheStoredCreationRuleInsteadOfDefaultSteps()
    {
        var service = new GameSnapshotService();
        var game = new Game("game-rule", GamePriority.Normal, new Scope());
        var specification = new GameServer.Games.Pipeline.GameItemCreationSpecification(
            "probe", "Probe", new Vector([1, 2]), new Vector([3, 4]));
        var template = new[] { GameServer.Games.Rules.GameRuleTemplates.CreateEmptyItem, GameServer.Games.Rules.GameRuleTemplates.AssignItemType };
        game.Tell(new GameServer.Games.Pipeline.CreateGameItemPipeline(game.Scope, specification).Build(template));

        var restored = service.RestoreGame(service.CaptureSnapshot(game));
        restored.ExecuteNextCommand();

        var item = restored.Scope.GetItem("probe");
        Assert.Equal("Probe", item.GetProperty("Type"));
        Assert.DoesNotContain("Position", item.PropertyNames);
        Assert.DoesNotContain("Speed", item.PropertyNames);
    }

    [Fact]
    public void SnapshotRoundTrip_UsesRegisteredCodecForCustomCommand()
    {
        var commandCodec = new SnapshotCommandCodec<SetScoreCommand>("SetScore",
            (writer, command) => writer.WriteNumber("score", command.Score),
            (arguments, game) => new SetScoreCommand(game.Scope, arguments.GetProperty("score").GetInt32()));
        var service = new GameSnapshotService(SnapshotCommandCodecRegistry.CreateDefault([commandCodec]));
        var game = new Game("game-score", GamePriority.Normal, new Scope());
        var sourceItem = new GameItem();
        sourceItem.SetProperty("Score", 0);
        game.Scope.Register("player", sourceItem);
        game.Tell(new SetScoreCommand(game.Scope, 7));

        var restored = service.RestoreGame(service.CaptureSnapshot(game));
        restored.ExecuteNextCommand();

        Assert.Equal(7, restored.Scope.GetItem("player").GetProperty("Score"));
        Assert.Equal(0, sourceItem.GetProperty("Score"));
    }

    [Fact]
    public void GameSnapshotService_CapturesAndRestoresGameSnapshot_Correctly()
    {
        var service = new GameSnapshotService();
        var scope = new Scope();
        var item = new GameItem();
        item.SetProperty("Position", new Vector([10, 20]));
        item.SetProperty("Angle", new Angle(45));
        item.SetProperty("IsAlive", true);
        item.SetProperty("Score", 10L);
        item.SetProperty("Multiplier", 2.0);
        scope.Register("ship1", item);

        var game = new Game("game-srp", GamePriority.High, scope);
        game.CommandQueue.Enqueue(new EmptyCommand());

        var snapshot = service.CaptureSnapshot(game);

        Assert.Equal("game-srp", snapshot.GameId);
        Assert.Equal(GamePriority.High, snapshot.Priority);
        Assert.Single(snapshot.Items);
        Assert.Single(snapshot.QueuedCommands!);

        var restoredGame = service.RestoreGame(snapshot);

        Assert.Equal("game-srp", restoredGame.GameId);
        Assert.Equal(GamePriority.High, restoredGame.Priority);
        Assert.True(restoredGame.Scope.Contains("ship1"));

        var restoredItem = restoredGame.Scope.GetItem("ship1");
        Assert.Equal(new Vector([10, 20]), restoredItem.GetProperty("Position"));
        Assert.Equal(new Angle(45), restoredItem.GetProperty("Angle"));
        Assert.Equal(true, restoredItem.GetProperty("IsAlive"));
        Assert.Equal(10L, restoredItem.GetProperty("Score"));
        Assert.Equal(2.0, restoredItem.GetProperty("Multiplier"));
        Assert.Equal(1, restoredGame.CommandQueue.Count);
    }

    [Fact]
    public void GameSnapshotService_QueuedCommands_PreservesCommandParametersAndExecutesAfterRestore()
    {
        var service = new GameSnapshotService();
        var scope = new Scope();
        var item = new GameItem();
        item.SetProperty("Position", new Vector([10, 20]));
        item.SetProperty("Speed", new Vector([5, 5]));
        scope.Register("ship1", item);

        var game = new Game("game-move", GamePriority.Normal, scope);
        game.Tell(new GameServer.Games.Pipeline.MoveGameItemCommand(scope, "ship1"));

        var snapshot = service.CaptureSnapshot(game);
        Assert.NotNull(snapshot.QueuedCommands);
        Assert.Single(snapshot.QueuedCommands);
        Assert.Contains("ship1", snapshot.QueuedCommands[0]);

        var restoredGame = service.RestoreGame(snapshot);
        Assert.Equal(1, restoredGame.CommandQueue.Count);

        restoredGame.ExecuteNextCommand();

        var restoredItem = restoredGame.Scope.GetItem("ship1");
        Assert.Equal(new Vector([15, 25]), restoredItem.GetProperty("Position"));
    }

    [Fact]
    public void GameSnapshotService_QueuedCreateItemCommand_PreservesSpecificationAndCreatesItemAfterRestore()
    {
        var service = new GameSnapshotService();
        var scope = new Scope();
        var game = new Game("game-create", GamePriority.High, scope);
        var spec = new GameServer.Games.Pipeline.GameItemCreationSpecification(
            "tank1",
            "Tank",
            new Vector([100, 200]),
            new Vector([10, -5]));

        game.Tell(new GameServer.Games.Pipeline.CreateGameItemPipeline(scope, spec).Build());

        var snapshot = service.CaptureSnapshot(game);
        Assert.NotNull(snapshot.QueuedCommands);
        Assert.Single(snapshot.QueuedCommands);
        Assert.Contains("tank1", snapshot.QueuedCommands[0]);
        Assert.Contains("Tank", snapshot.QueuedCommands[0]);

        var restoredGame = service.RestoreGame(snapshot);
        Assert.Equal(1, restoredGame.CommandQueue.Count);

        restoredGame.ExecuteNextCommand();

        Assert.True(restoredGame.Scope.Contains("tank1"));
        var tank = restoredGame.Scope.GetItem("tank1");
        Assert.Equal("Tank", tank.GetProperty(GameServer.Games.Pipeline.GameItemProperty.DomainType));
        Assert.Equal(new Vector([100, 200]), tank.GetProperty(GameServer.Games.Pipeline.GameItemProperty.Position));
        Assert.Equal(new Vector([10, -5]), tank.GetProperty(GameServer.Games.Pipeline.GameItemProperty.Speed));
    }

    [Fact]
    public void SnapshotRoundTrip_RestoresAwaitStateAndItsOriginalDeadline()
    {
        var awaitStartedAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var game = new Game("waiting", GamePriority.Normal, new Scope());
        game.SuspendForExternalEvent(awaitStartedAt);
        game.Tell(new EmptyCommand());
        var snapshotService = new GameSnapshotService();
        var codec = new JsonServerSnapshotCodec();

        var restored = snapshotService.RestoreGame(codec.Deserialize(codec.Serialize(snapshotService.CaptureSnapshot(game))));

        Assert.True(restored.IsAwaitingExternalEvent);
        Assert.Equal(TimeSpan.FromSeconds(30), restored.AwaitDuration(awaitStartedAt.AddSeconds(30)));
        Assert.Equal(1, restored.CommandQueue.Count);
    }

    private sealed class SetScoreCommand(IScope scope, int score) : ICommand
    {
        public int Score { get; } = score;

        public void Execute() => scope.GetItem("player").SetProperty("Score", Score);
    }
}

