namespace GameServer.Workers;

using System.Text.Json;
using GameServer.Messaging;
using Game = GameServer.Games.Game;

internal sealed class LocalGameRecipient(
    Game game,
    IServerCommandDeserializer commandDeserializer,
    IGameScheduler scheduler,
    int queueLimit,
    Action<string> onQueueOverflow) : IGameRecipient
{
    public Game Game { get; } = game;

    public string GameId => Game.GameId;

    public bool TryDeliver(InboundMessage message)
    {
        if (message.CommandName == ServerCommandNames.Resume)
        {
            return Resume();
        }

        if (Game.CommandQueue.Count >= queueLimit)
        {
            onQueueOverflow(GameId);
            return false;
        }

        if (Game.CommandQueue.IsSealedByTickMarker)
        {
            return false;
        }

        try
        {
            Game.Tell(commandDeserializer.Deserialize(message, Game));
        }
        catch (Exception exception) when (exception is ArgumentException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return false;
        }

        scheduler.NotifyCommandsQueued(Game);
        return true;
    }

    private bool Resume()
    {
        if (Game.IsAwaitingExternalEvent)
        {
            Game.ResumeFromExternalEvent();
        }
        else
        {
            Game.CommandQueue.TryResumePendingSuspension();
        }

        scheduler.NotifyCommandsQueued(Game);
        return true;
    }
}
