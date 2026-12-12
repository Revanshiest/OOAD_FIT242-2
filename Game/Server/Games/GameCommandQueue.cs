using GameServer.Resharding;
using GameServer.Workers;

namespace GameServer.Games;

using System.Collections.Concurrent;

public sealed class GameCommandQueue : IGameCommandQueue
{
    private readonly ConcurrentQueue<ICommand> _commands = new();
    private AdmissionState _admission = new Open();

    public int Count => _commands.Count;

    public bool HasCommands => _commands.Count > 0;

    public bool IsSealedByTickMarker => _admission.IsSealed;

    internal bool IsDrainedAfterTick => IsSealedByTickMarker && !HasCommands;

    internal bool AcceptClientCommand(Func<bool> enqueue) => _admission.AcceptClientCommand(enqueue);

    public void Enqueue(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        _admission.Enqueue(_commands, command);
    }

    public void EnqueueTickMarker(ICommand tickCommand)
    {
        ArgumentNullException.ThrowIfNull(tickCommand);
        _admission.EnqueueTickMarker(_commands, tickCommand);
        _admission = new Sealed();
    }

    private abstract class AdmissionState
    {
        public abstract bool IsSealed { get; }

        public abstract void Enqueue(ConcurrentQueue<ICommand> commands, ICommand command);

        public abstract void EnqueueTickMarker(ConcurrentQueue<ICommand> commands, ICommand command);

        public abstract bool AcceptClientCommand(Func<bool> enqueue);
    }

    private sealed class Open : AdmissionState
    {
        public override bool IsSealed => false;

        public override void Enqueue(ConcurrentQueue<ICommand> commands, ICommand command) => commands.Enqueue(command);

        public override void EnqueueTickMarker(ConcurrentQueue<ICommand> commands, ICommand command) => commands.Enqueue(command);

        public override bool AcceptClientCommand(Func<bool> enqueue) => enqueue();
    }

    private sealed class Sealed : AdmissionState
    {
        public override bool IsSealed => true;

        public override void Enqueue(ConcurrentQueue<ICommand> commands, ICommand command) =>
            throw new InvalidOperationException("Command queue is sealed by the tick marker and rejects client commands.");

        public override void EnqueueTickMarker(ConcurrentQueue<ICommand> commands, ICommand command) { }

        public override bool AcceptClientCommand(Func<bool> enqueue) => false;
    }

    public IReadOnlyList<ICommand> DequeueBatch(int maxCommandCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCommandCount, 1, nameof(maxCommandCount));

        int count = Math.Min(maxCommandCount, _commands.Count);
        var batch = new ICommand[count];
        foreach (var index in Enumerable.Range(0, count))
        {
            batch[index] = _commands.TryDequeue(out var command)
                ? command
                : throw new InvalidOperationException("Game queue changed during batch removal.");
        }
        return batch;
    }

    public IReadOnlyList<string> GetUnprocessedCommandsSnapshot()
    {
        return CaptureCommands(new CommandSnapshotRegistry());
    }

    internal IReadOnlyList<string> CaptureCommands(CommandSnapshotRegistry registry) =>
        _commands.Select(registry.Serialize).ToArray();

    internal void EnqueueRestoredCommands(IReadOnlyList<ICommand> commands)
    {
        if (IsSealedByTickMarker && commands.Count > 0)
        {
            throw new InvalidOperationException("Command queue is closed during snapshot restore.");
        }

        foreach (var command in commands)
        {
            _commands.Enqueue(command);
        }
    }

    internal void EnqueueTransferred(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _commands.Enqueue(command);
    }

    internal void ResumePendingSuspension()
    {
        var pending = _commands.OfType<IResumableSuspension>().FirstOrDefault(command => !command.ResumeRequested);
        pending?.RequestResume();
    }
}
