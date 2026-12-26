using GameServer.Combat;
using GameServer.Games;
using GameServer.Messaging;
using GameServer.Pregame;
using GameServer.Resharding;
using GameServer.Workers;
using GameActor = GameServer.Games.Game;

namespace Game.Tests.Server.Pregame;

public sealed class CombatTransferTests
{
    [Fact]
    public void QueuedCombatOperationsCanBeCapturedWithoutCredentials()
    {
        JsonServerCommandDeserializer decoder = new();
        CombatCommandRegistrar.Register(decoder, MatchmakingConfiguration.CreateDefault(), _ => { });
        var game = new GameActor(Guid.NewGuid().ToString(), GamePriority.Normal, new Scope());
        var message = new InboundMessage(0, game.GameId, "secret-token", CombatCommandNames.Fire,
            """{"itemId":"ship","unsolicited":"not-a-command-field"}""")
        { AuthenticatedPlayerId = "alice" };
        game.Tell(decoder.Deserialize(message, game));
        game.Tell(decoder.Deserialize(new(0, game.GameId, "", CombatCommandNames.ServerAdvanceTick, "{}"), game));

        var service = new GameSnapshotService(new CommandSnapshotRegistry(decoder: decoder));
        var snapshot = service.CaptureSnapshot(game);
        var restored = service.RestoreGame(snapshot);
        Assert.Equal(snapshot.QueuedCommands, service.CaptureSnapshot(restored).QueuedCommands);
        Assert.Equal((0, 1), restored.ExecuteBatch(1));
        Assert.Equal((1, 0), restored.ExecuteBatch(1));
        Assert.Equal(2, snapshot.QueuedCommands!.Count);
        Assert.DoesNotContain(snapshot.QueuedCommands!, item => item.Contains("secret-token") || item.Contains("unsolicited"));
    }
}
