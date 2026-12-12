namespace GameServer.Games;

using GameServer.Messaging;

public sealed class Game : IGameRecipient, IActor
{
    private readonly GameCommandQueue _commandQueue = new();
    private readonly Dictionary<string, IActor> _childActors = new();
    private ExecutionState _state = new ActiveState();
    private bool _awaitExpiryHeld;

    public Game(string gameId, GamePriority priority, IScope scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentNullException.ThrowIfNull(scope);
        GameId = gameId;
        Priority = priority;
        Scope = scope;
    }

    public string GameId { get; }

    public string ActorId => GameId;

    public GamePriority Priority { get; }

    public IScope Scope { get; }

    public GameCommandQueue CommandQueue => _commandQueue;

    public bool IsAwaitingExternalEvent => !CanExecuteCommands;

    internal DateTimeOffset? AwaitingSince => _state.AwaitingSince;

    internal bool CanExecuteCommands => _state.CanExecuteCommands;

    internal bool HasReadyCommands => CanExecuteCommands && _commandQueue.HasCommands;

    internal bool HasUnfinishedShutdownWork =>
        CanExecuteCommands && (_commandQueue.HasCommands || !_commandQueue.IsSealedByTickMarker);

    public IReadOnlyCollection<IActor> ChildActors => _childActors.Values;

    public void Tell(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _commandQueue.Enqueue(command);
    }

    public void SendMessage(IActor targetActor, ICommand command)
    {
        ArgumentNullException.ThrowIfNull(targetActor);
        ArgumentNullException.ThrowIfNull(command);
        targetActor.Tell(command);
    }

    public IActor CreateChildActor(string childActorId, GamePriority priority)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(childActorId);

        using var parentScope = GameServer.Workers.GameExecutionScope.Enter(Scope.IocScope);
        var childActor = new Game(childActorId, priority, new Scope());
        _childActors[childActorId] = childActor;
        return childActor;
    }

    public TimeSpan AwaitDuration(DateTimeOffset currentTime) => _state.GetAwaitDuration(GameId, currentTime);

    public void SuspendForExternalEvent(DateTimeOffset currentTime) => _state = new AwaitingState(currentTime);

    public void ResumeFromExternalEvent() => _state = _state.Resume(GameId);

    internal void HandleResume() => _state = _state.HandleResume(_commandQueue);

    internal bool HasAwaitExpired(DateTimeOffset currentTime, TimeSpan maximumDuration) =>
        !_awaitExpiryHeld && _state.HasAwaitExpired(currentTime, maximumDuration);

    internal void HoldAwaitExpiry() => _awaitExpiryHeld = true;

    internal void ReleaseAwaitExpiry() => _awaitExpiryHeld = false;

    private abstract class ExecutionState
    {
        public virtual DateTimeOffset? AwaitingSince => null;
        public abstract bool CanExecuteCommands { get; }

        public abstract void EnsureCanExecuteCommands(string gameId);

        public abstract bool HasAwaitExpired(DateTimeOffset currentTime, TimeSpan maximumDuration);

        public abstract ExecutionState HandleResume(GameCommandQueue queue);

        public abstract ExecutionState Resume(string gameId);

        public abstract TimeSpan GetAwaitDuration(string gameId, DateTimeOffset currentTime);
    }

    private sealed class ActiveState : ExecutionState
    {
        public override bool CanExecuteCommands => true;

        public override void EnsureCanExecuteCommands(string gameId) { }

        public override bool HasAwaitExpired(DateTimeOffset currentTime, TimeSpan maximumDuration) => false;

        public override ExecutionState HandleResume(GameCommandQueue queue)
        {
            queue.ResumePendingSuspension();
            return this;
        }

        public override ExecutionState Resume(string gameId) => throw CreateNotAwaitingException(gameId);

        public override TimeSpan GetAwaitDuration(string gameId, DateTimeOffset currentTime) => throw CreateNotAwaitingException(gameId);

        private static InvalidOperationException CreateNotAwaitingException(string gameId) =>
            new($"Game '{gameId}' is not awaiting an external event.");
    }

    private sealed class AwaitingState(DateTimeOffset startedAt) : ExecutionState
    {
        public override DateTimeOffset? AwaitingSince => startedAt;
        public override bool CanExecuteCommands => false;

        public override void EnsureCanExecuteCommands(string gameId) =>
            throw new InvalidOperationException($"Game '{gameId}' is awaiting an external event.");

        public override bool HasAwaitExpired(DateTimeOffset currentTime, TimeSpan maximumDuration) =>
            currentTime - startedAt > maximumDuration;

        public override ExecutionState HandleResume(GameCommandQueue queue) => new ActiveState();

        public override ExecutionState Resume(string gameId) => new ActiveState();

        public override TimeSpan GetAwaitDuration(string gameId, DateTimeOffset currentTime) => currentTime - startedAt;
    }

    public void ExecuteNextCommand()
    {
        _state.EnsureCanExecuteCommands(GameId);
        using var scope = GameServer.Workers.GameExecutionScope.Enter(Scope.IocScope);

        var batch = _commandQueue.DequeueBatch(1);
        var command = batch.Count > 0
            ? batch[0]
            : throw new InvalidOperationException($"Game '{GameId}' has no commands to execute.");

        command.Execute();
    }

    public (int DispatchedCount, int FailedCount) ExecuteBatch(
        int maxCommandCount,
        Action<ICommand, Exception>? onCommandFailed = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCommandCount, 1, nameof(maxCommandCount));
        using var scope = GameServer.Workers.GameExecutionScope.Enter(Scope.IocScope);
        int dispatched = 0;
        int failed = 0;

        while (dispatched + failed < maxCommandCount && HasReadyCommands)
        {
            var command = _commandQueue.DequeueBatch(1)[0];
            try
            {
                command.Execute();
                dispatched++;
            }
            catch (Exception exception)
            {
                failed++;
                global::Game.OperationFailures.Notify(onCommandFailed, observer => observer(command, exception));
            }
        }

        return (dispatched, failed);
    }
}
