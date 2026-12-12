namespace GameServer.Workers;

using Game.Commands;
using GameServer.Messaging;
using GameServer.Resharding;
using Game = GameServer.Games.Game;

internal sealed class OutgoingGameTransfers(
    IGameScheduler scheduler,
    ISecondaryRouter router,
    IGameSnapshotService snapshots,
    GameWorkerSupportServices services)
{
    private readonly Dictionary<string, PendingTransfer> _pending = new();

    public bool HasPendingTransfers => _pending.Count > 0;

    public bool TryBegin(string gameId, int targetThreadId, Action? publishRoute = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(targetThreadId);

        var game = scheduler.FindGame(gameId);
        if (game is null || !_pending.TryAdd(gameId, new PendingTransfer(targetThreadId, publishRoute)))
        {
            return false;
        }

        try
        {
            game.HoldAwaitExpiry();
            game.CommandQueue.EnqueueTickMarker(new EmptyCommand());
            scheduler.NotifyCommandsQueued(game);
            return true;
        }
        catch
        {
            _pending.Remove(gameId);
            game.ReleaseAwaitExpiry();
            throw;
        }
    }

    public bool? TryBuffer(InboundMessage message)
    {
        return _pending.TryGetValue(message.GameId, out var transfer)
            ? transfer.Buffer(message)
            : null;
    }

    public void TransferReadyGames()
    {
        foreach (var (gameId, transfer) in _pending.ToArray())
        {
            var game = scheduler.FindGame(gameId);
            if (game is null)
            {
                _pending.Remove(gameId);
                continue;
            }

            try
            {
                if (game.CommandQueue.IsDrainedAfterTick || game.IsAwaitingExternalEvent)
                {
                    AdvanceTransfer(game, transfer);
                }
            }
            catch (Exception exception)
            {
                global::Game.OperationFailures.Record("migration.transfer", exception, gameId);
            }
        }
    }

    public void Transfer(Game game, int targetThreadId)
    {
        if (!TryBegin(game.GameId, targetThreadId))
        {
            throw new InvalidOperationException($"Game transfer already pending: gameId={game.GameId}.");
        }
    }

    private void AdvanceTransfer(Game game, PendingTransfer transfer)
    {
        if (transfer.Receipt is { IsAccepted: true })
        {
            CompleteTransfer(game, transfer);
            return;
        }

        if (transfer.Receipt is null || transfer.Receipt.IsRejected)
        {
            var writer = services.TransitResolver.ResolveWriter(transfer.TargetThreadId);
            var snapshot = snapshots.CaptureSnapshot(game);
            var receipt = new TransferReceipt();
            var message = new InboundMessage(
                transfer.TargetThreadId, game.GameId, "system", ServerCommandNames.MigrateIn,
                services.SnapshotCodec.Serialize(snapshot))
            {
                TransferReceipt = receipt
            };
            services.OverflowSink.Deliver(message, writer);
            transfer.Receipt = receipt;
        }
    }

    private void CompleteTransfer(Game game, PendingTransfer transfer)
    {
        var writer = services.TransitResolver.ResolveWriter(transfer.TargetThreadId);
        while (transfer.Messages.TryPeek(out var message))
        {
            if (!writer.TryWrite(message with { IsForwardedFromMigration = true }))
            {
                return;
            }

            transfer.Messages.Dequeue();
        }

        transfer.PublishRoute?.Invoke();
        var forwardingRecipient = new GameProxy(game.GameId, writer, services.OverflowSink);
        scheduler.Unregister(game.GameId, GameTerminationReason.GameTransferred);
        router.RegisterRecipient(game.GameId, forwardingRecipient);
        _pending.Remove(game.GameId);
    }

    private sealed class PendingTransfer(int targetThreadId, Action? publishRoute)
    {
        public int TargetThreadId { get; } = targetThreadId;

        public Action? PublishRoute { get; } = publishRoute;

        public TransferReceipt? Receipt { get; set; }

        public Queue<InboundMessage> Messages { get; } = new();

        public bool Buffer(InboundMessage message)
        {
            if (Messages.Count >= GameWorkerSettings.DefaultMaxQueueLength)
            {
                return false;
            }

            Messages.Enqueue(message);
            return true;
        }
    }
}
