namespace Game.Tests.Server.Workers;

using Game;
using Game.Commands;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.IoC;
using GameServer.Messaging;
using GameServer.Workers;
using Game = GameServer.Games.Game;

public class JsonServerCommandDeserializerTests
{
    private static readonly DateTimeOffset TestTimestamp = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly JsonServerCommandDeserializer _deserializer = new(new FixedTimeProvider(TestTimestamp));

    [Fact]
    public void Deserialize_ClampsSpeedComponents_ToMaximumMagnitude()
    {
        var targetGame = new Game("game-1", GamePriority.Normal, new Scope());
        var message = new InboundMessage(
            0,
            "game-1",
            "token",
            ServerCommandNames.CreateItem,
            """{"itemId":"ship1","type":"Ship","position":[1,2],"speed":[999999,5]}""");

        _deserializer.Deserialize(message, targetGame).Execute();

        Assert.Equal(
            new Vector(new[] { JsonServerCommandDeserializer.MaxSpeedMagnitude, 5 }),
            targetGame.Scope.GetItem("ship1").GetProperty(GameItemProperty.Speed));
    }

    [Fact]
    public void Deserialize_ClampsPositionComponents_ToMaximumMagnitude()
    {
        var targetGame = new Game("game-1", GamePriority.Normal, new Scope());
        var message = new InboundMessage(
            0,
            "game-1",
            "token",
            ServerCommandNames.CreateItem,
            """{"itemId":"ship1","type":"Ship","position":[-999999,2],"speed":[0,1]}""");

        _deserializer.Deserialize(message, targetGame).Execute();

        Assert.Equal(
            new Vector(new[] { -JsonServerCommandDeserializer.MaxCoordinateMagnitude, 2 }),
            targetGame.Scope.GetItem("ship1").GetProperty(GameItemProperty.Position));
    }

    [Fact]
    public void Deserialize_KeepsComponentsAtExactMagnitudeBoundary()
    {
        var targetGame = new Game("game-1", GamePriority.Normal, new Scope());
        var boundarySpeed = JsonServerCommandDeserializer.MaxSpeedMagnitude;
        var message = new InboundMessage(
            0,
            "game-1",
            "token",
            ServerCommandNames.CreateItem,
            $$"""{"itemId":"ship1","type":"Ship","position":[0,0],"speed":[{{boundarySpeed}},-{{boundarySpeed}}]}""");

        _deserializer.Deserialize(message, targetGame).Execute();

        Assert.Equal(
            new Vector(new[] { boundarySpeed, -boundarySpeed }),
            targetGame.Scope.GetItem("ship1").GetProperty(GameItemProperty.Speed));
    }

    [Fact]
    public void Deserialize_ThrowsKeyNotFoundException_WhenRequiredArgumentIsMissing()
    {
        var targetGame = new Game("game-1", GamePriority.Normal, new Scope());
        var message = new InboundMessage(0, "game-1", "token", ServerCommandNames.Move, """{"wrongField":"x"}""");

        Assert.Throws<KeyNotFoundException>(() => _deserializer.Deserialize(message, targetGame));
    }

    [Fact]
    public void Deserialize_ThrowsArgumentException_WhenCommandNameIsUnknown()
    {
        var targetGame = new Game("game-1", GamePriority.Normal, new Scope());
        var message = new InboundMessage(0, "game-1", "token", "Teleport", "{}");

        Assert.Throws<ArgumentException>(() => _deserializer.Deserialize(message, targetGame));
    }

    [Fact]
    public void Deserialize_ProducesSuspendCommand_BoundToTargetGame()
    {
        var targetGame = new Game("game-1", GamePriority.Normal, new Scope());
        var message = new InboundMessage(0, "game-1", "token", ServerCommandNames.Suspend, "{}");

        _deserializer.Deserialize(message, targetGame).Execute();

        Assert.True(targetGame.IsAwaitingExternalEvent);
    }

    [Fact]
    public void Deserializer_UsesGamesCreateItemStrategy_WhenRegisteredInIoC()
    {
        using var testScope = IoCTestScope.Initialize();

        new RegisterIoCDependencyGameItemPipeline().Execute();

        var deserializer = new JsonServerCommandDeserializer(new FixedTimeProvider(TestTimestamp));
        var game = new Game("game-ioc-1", GamePriority.Normal, new Scope());

        var message = new InboundMessage(
            0,
            "game-ioc-1",
            "token",
            ServerCommandNames.CreateItem,
            """{"itemId":"item1","type":"Tank","position":[10,20],"speed":[1,2]}""");

        var command = deserializer.Deserialize(message, game);
        Assert.NotNull(command);

        command.Execute();

        Assert.True(game.Scope.Contains("item1"));
        var item = game.Scope.GetItem("item1");
        Assert.Equal("Tank", item.GetProperty(GameItemProperty.DomainType));
        Assert.Equal(new Vector([10, 20]), item.GetProperty(GameItemProperty.Position));
    }

    [Fact]
    public void JsonServerCommandDeserializer_AllowsCustomCommands_AndIoCResolution()
    {
        using var testScope = IoCTestScope.Initialize();
        var deserializer = new JsonServerCommandDeserializer();
        var game = new Game("game-1", GamePriority.Normal, new Scope());

        bool customCommandExecuted = false;
        deserializer.RegisterCommandFactory("Rotate", (json, g) =>
        {
            return new ActionCommand(() => customCommandExecuted = true);
        });

        var message = new InboundMessage(0, "game-1", "tok", "Rotate", "{}");
        var cmd = deserializer.Deserialize(message, game);
        cmd.Execute();
        Assert.True(customCommandExecuted);

        bool iocCommandExecuted = false;
        Ioc.Resolve<ICommand>("IoC.Register", "Server.Commands.Fire", (Func<object[], object>)(args =>
        {
            return new ActionCommand(() => iocCommandExecuted = true);
        })).Execute();

        var fireMessage = new InboundMessage(0, "game-1", "tok", "Fire", "{}");
        var fireCmd = deserializer.Deserialize(fireMessage, game);
        fireCmd.Execute();
        Assert.True(iocCommandExecuted);
    }

    [Fact]
    public void Deserialize_CommandCanReadJsonArgumentsWhenExecutedLater()
    {
        var game = new Game("game-1", GamePriority.Normal, new Scope());
        var message = new InboundMessage(0, game.GameId, "token", "ReadArgs", """{"amount":7}""");
        var amount = 0;
        _deserializer.RegisterCommandFactory("ReadArgs",
            (arguments, _) => new ActionCommand(() => amount = arguments.GetProperty("amount").GetInt32()));

        var command = _deserializer.Deserialize(message, game);
        command.Execute();

        Assert.Equal(7, amount);
    }

    [Fact]
    public void Deserialize_DoesNotFallbackWhenRegisteredIoCCommandFactoryFails()
    {
        using var testScope = IoCTestScope.Initialize();
        var game = new Game("game-1", GamePriority.Normal, new Scope());
        var message = new InboundMessage(0, game.GameId, "token", "Probe", "{}");
        var failure = new InvalidOperationException("Command factory failed.");
        Ioc.Resolve<ICommand>("IoC.Register", "Server.Commands.Probe", (Func<object[], object>)(_ => throw failure)).Execute();
        Ioc.Resolve<ICommand>("IoC.Register", "Server.CommandFactory.Probe",
            (Func<object[], object>)(_ => (Func<System.Text.Json.JsonElement, Game, ICommand>)((_, _) => new EmptyCommand()))).Execute();

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => _deserializer.Deserialize(message, game)));
    }

    private sealed class ActionCommand(Action action) : ICommand
    {
        public void Execute() => action();
    }
}
