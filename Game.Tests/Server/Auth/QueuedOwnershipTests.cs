using GameServer.Auth.Domain;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;
using Moq;
using GameActor = GameServer.Games.Game;

namespace Game.Tests.Server.Auth;

public sealed class QueuedOwnershipTests
{
    private readonly JsonServerCommandDeserializer _commands = new();
    private readonly GameActor _source = new("battle", GamePriority.Normal, new Scope());

    private static InboundMessage Create => new(0, "battle", "private-token", ServerCommandNames.CreateItem,
        """{"itemId":"ship","type":"Ship","position":[0,0],"speed":[2,1]}""")
    { AuthenticatedPlayerId = "alice" };

    private static InboundMessage Move => Create with
    {
        CommandName = ServerCommandNames.Move,
        CommandArguments = """{"itemId":"ship"}"""
    };

    [Fact]
    public void QueuedCreationPreservesOwnerWithoutCopyingCredentials()
    {
        _source.Tell(_commands.Deserialize(Create, _source));

        var destination = Transfer();
        Assert.Equal((1, 0), destination.ExecuteBatch(1));
        Assert.True(GameItemOwnershipPolicy.IsOwnedBy(destination.Scope.GetItem("ship"), PlayerId.Parse("alice")));
    }

    [Fact]
    public void RestoredActionsCheckCurrentOwnerAtExecutionInOriginalOrder()
    {
        _source.Tell(_commands.Deserialize(Create, _source));
        _source.Tell(_commands.Deserialize(Move with { AuthenticatedPlayerId = "other" }, _source));
        _source.Tell(_commands.Deserialize(Move, _source));

        var destination = Transfer();
        Assert.Equal((1, 0), destination.ExecuteBatch(1));
        Assert.Equal((0, 1), destination.ExecuteBatch(1));
        Assert.Equal((1, 0), destination.ExecuteBatch(1));
        Assert.Equal(new Vector([2, 1]), destination.Scope.GetItem("ship").GetProperty(GameItemProperty.Position));
        Assert.False(destination.CommandQueue.HasCommands);
    }

    [Fact]
    public void RegisteredActionRunsOnlyOnBehalfOfOwner()
    {
        var action = new Mock<ICommand>(MockBehavior.Strict);
        action.Setup(command => command.Execute());
        _commands.RegisterCommandFactory(ServerCommandNames.Move, (_, _) => action.Object);
        _commands.Deserialize(Create, _source).Execute();

        _commands.Deserialize(Move, _source).Execute();
        Assert.Throws<UnauthorizedAccessException>(() =>
            _commands.Deserialize(Move with { AuthenticatedPlayerId = "other" }, _source).Execute());
        action.Verify(command => command.Execute(), Times.Once);
    }

    private GameActor Transfer()
    {
        GameSnapshotService service = new();
        JsonServerSnapshotCodec codec = new();
        string payload = codec.Serialize(service.CaptureSnapshot(_source));
        Assert.DoesNotContain(Create.AuthToken, payload);
        return service.RestoreGame(codec.Deserialize(payload));
    }
}
