namespace GameServer.Resharding;

using GameServer.Messaging;

internal sealed class LocalGameTransfer(
    GameMigrationRequest request,
    IReshardingTable routes)
{
    private readonly TaskCompletionSource<bool> _installation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _installationGate = new();

    public GameMigrationRequest Request { get; } = request;

    public Task<bool> Installation => _installation.Task;

    public bool TryInstall(Func<bool> installSnapshot)
    {
        lock (_installationGate)
        {
            if (Installation.IsCompleted)
            {
                return false;
            }

            var installed = false;
            try
            {
                installed = installSnapshot();
                return installed;
            }
            finally
            {
                _installation.SetResult(installed);
            }
        }
    }

    public void Reject()
    {
        lock (_installationGate)
        {
            _installation.TrySetResult(false);
        }
    }

    public void PublishRoute() => routes.SetRoute(Request.GameId, Request.TargetThreadId);
}

internal enum TransferOutcome
{
    InProgress,
    Rollback,
    ReadyToPublish
}

internal sealed class PendingLocalTransfer(
    LocalGameTransfer transfer,
    IMessageQueueWriter<InboundMessage> destination,
    InboundMessage snapshotMessage,
    DateTimeOffset expiresAt)
{
    private TransferState _state = WaitingToPost.Instance;
    private readonly InboundMessage _snapshotMessage = snapshotMessage;
    private readonly DateTimeOffset _expiresAt = expiresAt;

    public LocalGameTransfer Transfer { get; } = transfer;

    public IMessageQueueWriter<InboundMessage> Destination { get; } = destination;

    private readonly Queue<InboundMessage> _bufferedMessages = new();

    public void Buffer(InboundMessage message) => _bufferedMessages.Enqueue(message);

    public IReadOnlyList<InboundMessage> CopyBufferedMessages() => _bufferedMessages.ToArray();

    public TransferOutcome Advance(DateTimeOffset currentTime)
    {
        _state = _state.Advance(this, currentTime);
        return _state.Outcome;
    }

    private abstract class TransferState
    {
        public virtual TransferOutcome Outcome => TransferOutcome.InProgress;

        public abstract TransferState Advance(PendingLocalTransfer pending, DateTimeOffset currentTime);
    }

    private sealed class WaitingToPost : TransferState
    {
        public static WaitingToPost Instance { get; } = new();

        public override TransferState Advance(PendingLocalTransfer pending, DateTimeOffset currentTime)
        {
            if (currentTime >= pending._expiresAt)
            {
                pending.Transfer.Reject();
                return Rollback.Instance;
            }

            return pending.Destination.TryWrite(pending._snapshotMessage) ? WaitingForInstallation.Instance : this;
        }
    }

    private sealed class WaitingForInstallation : TransferState
    {
        public static WaitingForInstallation Instance { get; } = new();

        public override TransferState Advance(PendingLocalTransfer pending, DateTimeOffset currentTime)
        {
            if (currentTime >= pending._expiresAt)
            {
                pending.Transfer.Reject();
            }

            if (!pending.Transfer.Installation.IsCompleted)
            {
                return this;
            }

            return pending.Transfer.Installation.Result
                ? ForwardingBufferedMessages.Instance.Advance(pending, currentTime)
                : Rollback.Instance;
        }
    }

    private sealed class ForwardingBufferedMessages : TransferState
    {
        public static ForwardingBufferedMessages Instance { get; } = new();

        public override TransferState Advance(PendingLocalTransfer pending, DateTimeOffset currentTime)
        {
            while (pending._bufferedMessages.TryPeek(out var message) && pending.Destination.TryWrite(message))
            {
                pending._bufferedMessages.Dequeue();
            }

            return pending._bufferedMessages.Count == 0 ? ReadyToPublish.Instance : this;
        }
    }

    private sealed class Rollback : TransferState
    {
        public static Rollback Instance { get; } = new();

        public override TransferOutcome Outcome => TransferOutcome.Rollback;

        public override TransferState Advance(PendingLocalTransfer pending, DateTimeOffset currentTime) => this;
    }

    private sealed class ReadyToPublish : TransferState
    {
        public static ReadyToPublish Instance { get; } = new();

        public override TransferOutcome Outcome => TransferOutcome.ReadyToPublish;

        public override TransferState Advance(PendingLocalTransfer pending, DateTimeOffset currentTime) =>
            ForwardingBufferedMessages.Instance.Advance(pending, currentTime);
    }
}
