using GameServer.Workers;

namespace GameServer.Games;

public sealed class GameCommandQueue : IGameCommandQueue
{
    private readonly Queue<ICommand> _commands = new();

    public int Count => _commands.Count;

    public bool HasCommands => _commands.Count > 0;

    public bool IsSealedByTickMarker { get; private set; }

    public void Enqueue(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (IsSealedByTickMarker)
        {
            throw new InvalidOperationException("Command queue is sealed by the tick marker and rejects client commands.");
        }

        _commands.Enqueue(command);
    }

    public void EnqueueTickMarker(ICommand tickCommand)
    {
        ArgumentNullException.ThrowIfNull(tickCommand);

        if (IsSealedByTickMarker)
        {
            return;
        }

        _commands.Enqueue(tickCommand);
        IsSealedByTickMarker = true;
    }

    public IReadOnlyList<ICommand> DequeueBatch(int maxCommandCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCommandCount, 1, nameof(maxCommandCount));

        int count = Math.Min(maxCommandCount, _commands.Count);
        return Enumerable.Range(0, count).Select(_ => _commands.Dequeue()).ToArray();
    }

    public IReadOnlyList<ICommand> CopyPendingCommands()
    {
        return _commands.ToArray();
    }

    internal bool TryResumePendingSuspension()
    {
        return _commands.OfType<SuspendGameCommand>().Any(command => command.TryRequestResume());
    }
}
