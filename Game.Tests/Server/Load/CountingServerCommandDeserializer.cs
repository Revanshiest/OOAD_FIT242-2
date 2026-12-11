namespace Game.Tests.Server.Load;

using GameServer.Messaging;
using GameServer.Workers;
using GameServer.Scaling;
using Game = GameServer.Games.Game;

public sealed class CountingServerCommandDeserializer(IServerCommandDeserializer innerDeserializer) : IServerCommandDeserializer
{
    private int _executedCount;

    public int ExecutedCount => Volatile.Read(ref _executedCount);

    public ICommand Deserialize(InboundMessage message, Game targetGame)
    {
        var command = innerDeserializer.Deserialize(message, targetGame);
        return new CountedCommand(command, () => Interlocked.Increment(ref _executedCount));
    }

    private sealed class CountedCommand(ICommand innerCommand, Action countExecution) : ICommand
    {
        public void Execute()
        {
            innerCommand.Execute();
            countExecution();
        }
    }
}
