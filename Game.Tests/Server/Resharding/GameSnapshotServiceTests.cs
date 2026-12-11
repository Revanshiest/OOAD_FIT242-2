namespace Game.Tests.Server.Resharding;

using Game;
using Game.Commands;
using GameServer.Games;
using GameServer.Resharding;
using System.Text.Json.Nodes;
using Game = GameServer.Games.Game;

public class GameSnapshotServiceTests
{
    [Fact]
    public void RoundTrip_PreservesAwaitingStateAndNumericPropertyTypes()
    {
        var game = new Game("game-paused", GamePriority.Normal, new Scope());
        game.SuspendForExternalEvent(DateTimeOffset.UnixEpoch);
        game.Tell(new EmptyCommand());
        var item = new GameItem();
        item.SetProperty("Fuel", 1L);
        item.SetProperty("Throttle", 1.0);
        game.Scope.Register("ship", item);
        var service = new GameSnapshotService();
        var codec = new JsonServerSnapshotCodec();

        var restored = service.RestoreGame(codec.Deserialize(codec.Serialize(service.CaptureSnapshot(game))));

        Assert.True(restored.IsAwaitingExternalEvent);
        Assert.Equal(TimeSpan.FromSeconds(1), restored.AwaitDuration(DateTimeOffset.UnixEpoch.AddSeconds(1)));
        Assert.Equal((0, 0), restored.ExecuteBatch(1));
        Assert.IsType<long>(restored.Scope.GetItem("ship").GetProperty("Fuel"));
        Assert.IsType<double>(restored.Scope.GetItem("ship").GetProperty("Throttle"));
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
    public void RegisteredCommand_RestoresParametersAndExecutesAgainstRestoredScope()
    {
        var registry = new CommandSnapshotRegistry();
        registry.Register<SetFuelCommand>("Test.SetFuel",
            command => new JsonObject { ["amount"] = command.Amount },
            (root, _, scope) => new SetFuelCommand(scope, root.GetProperty("amount").GetInt32()));
        var game = new Game("game-fuel", GamePriority.Normal, new Scope());
        game.Scope.Register("ship", new GameItem());
        game.Tell(new SetFuelCommand(game.Scope, 42));
        var service = new GameSnapshotService(registry);

        var restored = service.RestoreGame(service.CaptureSnapshot(game));
        restored.ExecuteNextCommand();

        Assert.Equal(42, restored.Scope.GetItem("ship").GetProperty("Fuel"));
        Assert.DoesNotContain("Fuel", game.Scope.GetItem("ship").PropertyNames);
    }

    [Theory]
    [InlineData("LegacyCommand")]
    [InlineData("""{"command":"Unregistered","amount":42}""")]
    [InlineData("{")]
    [InlineData("""{"command":null}""")]
    [InlineData("""{"command":"Move"}""")]
    public void UnrestorableCommand_RejectsMergeAndLeavesExistingGameIntact(string descriptor)
    {
        var snapshot = new GameSnapshot("test", GamePriority.Normal, [new("new-item", """{"Fuel":100}""")], [descriptor, "EmptyCommand"]);
        var service = new GameSnapshotService();
        var game = new Game("test", GamePriority.Normal, new Scope());
        game.Scope.Register("existing-item", new GameItem());
        game.Tell(new EmptyCommand());

        Assert.NotNull(Record.Exception(() => service.MergeInto(game, snapshot)));

        Assert.False(game.Scope.Contains("new-item"));
        Assert.True(game.Scope.Contains("existing-item"));
        Assert.Equal(1, game.CommandQueue.Count);
        Assert.Equal((1, 0), game.ExecuteBatch(2));
    }

    private sealed class SetFuelCommand(IScope scope, int amount) : ICommand
    {
        public int Amount { get; } = amount;

        public void Execute() => scope.GetItem("ship").RequireMutable().SetProperty("Fuel", Amount);
    }

}

