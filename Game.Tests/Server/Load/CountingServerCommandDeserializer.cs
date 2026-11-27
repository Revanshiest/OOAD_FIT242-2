namespace Game.Tests.Server.Load;

using GameServer.Messaging;
using GameServer.Workers;
using Game = GameServer.Games.Game;

public sealed class CountingServerCommandDeserializer(IServerCommandDeserializer innerDeserializer) : IServerCommandDeserializer
{
    private int _executedMoveCount;

    public int ExecutedMoveCount => Volatile.Read(ref _executedMoveCount);

    public ICommand Deserialize(InboundMessage message, Game targetGame)
    {
        var command = innerDeserializer.Deserialize(message, targetGame);
        return message.CommandName == ServerCommandNames.Move
            ? new CountedCommand(command, () => Interlocked.Increment(ref _executedMoveCount))
            : command;
    }

    private sealed class CountedCommand(ICommand innerCommand, Action onSuccess) : ICommand
    {
        public void Execute()
        {
            innerCommand.Execute();
            onSuccess();
        }
    }
}

public sealed record LoadRunResult(
    int SentMessages,
    int ProcessedMessages,
    double ElapsedTotalSeconds,
    double ProcessedMessagesPerSecond,
    IReadOnlyList<int> GameCountsByWorker);
