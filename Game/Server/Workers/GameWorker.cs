using System.Collections.Concurrent;
using System.Text.Json;

namespace GameServer.Workers;

using Game.Commands;
using GameServer.Messaging;
using GameServer.Resharding;
using Game = GameServer.Games.Game;

public sealed class GameWorker : IGameWorker
{
    private readonly int _threadId;
    private readonly IMessageQueueReader<InboundMessage> _inputQueue;
    private readonly ISecondaryRouter _secondaryRouter;
    private readonly IGameScheduler _scheduler;
    private readonly IGameSnapshotService _snapshotService;
    private readonly GameWorkerSupportServices _supportServices;
    private readonly ConcurrentDictionary<string, Func<InboundMessage, bool>> _controlHandlers;
    private readonly OutgoingGameTransfers _outgoingTransfers;
    private volatile WorkerState _state = new AcceptingState();
    private int _cycleInProgress;

    public GameWorker(
        IMessageQueueReader<InboundMessage> inputReader,
        IGameScheduler scheduler,
        IServerCommandDeserializer commandDeserializer,
        IGameFactory gameFactory,
        GameWorkerSettings settings,
        GameWorkerSupportServices supportServices)
        : this(
            0,
            inputReader,
            new SecondaryRouter(scheduler, commandDeserializer, gameFactory, settings),
            scheduler,
            new GameSnapshotService(),
            supportServices,
            null)
    {
    }

    public GameWorker(
        int threadId,
        IMessageQueueReader<InboundMessage> inputQueue,
        ISecondaryRouter secondaryRouter,
        IGameScheduler scheduler,
        IGameSnapshotService snapshotService,
        GameWorkerSupportServices supportServices)
        : this(
            threadId,
            inputQueue,
            secondaryRouter,
            scheduler,
            snapshotService,
            supportServices,
            null)
    {
    }

    public GameWorker(
        int threadId,
        IMessageQueueReader<InboundMessage> inputQueue,
        ISecondaryRouter secondaryRouter,
        IGameScheduler scheduler,
        IGameSnapshotService snapshotService,
        GameWorkerSupportServices supportServices,
        IReadOnlyDictionary<string, Func<InboundMessage, bool>>? customControlHandlers)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threadId, nameof(threadId));
        ArgumentNullException.ThrowIfNull(inputQueue);
        ArgumentNullException.ThrowIfNull(secondaryRouter);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(snapshotService);
        ArgumentNullException.ThrowIfNull(supportServices);

        _threadId = threadId;
        _inputQueue = inputQueue;
        _secondaryRouter = secondaryRouter;
        _scheduler = scheduler;
        _snapshotService = snapshotService;
        _supportServices = supportServices;
        _outgoingTransfers = new OutgoingGameTransfers(scheduler, secondaryRouter, snapshotService, supportServices);

        _controlHandlers = new ConcurrentDictionary<string, Func<InboundMessage, bool>>
        {
            [ServerCommandNames.Resume] = HandleResumeMessage,
            [ServerCommandNames.TickMarker] = HandleTickMarkerMessage,
            [ServerCommandNames.MigrateOut] = HandleMigrateOutMessage,
            [ServerCommandNames.MigrateIn] = HandleMigrateInMessage
        };

        foreach (var customControlHandler in customControlHandlers ?? Enumerable.Empty<KeyValuePair<string, Func<InboundMessage, bool>>>())
        {
            RegisterControlHandler(customControlHandler.Key, customControlHandler.Value);
        }
    }

    public void RegisterControlHandler(string commandName, Func<InboundMessage, bool> handler)
    {
        ValidateControlCommandName(commandName);
        ArgumentNullException.ThrowIfNull(handler);

        _controlHandlers[commandName] = handler;
    }

    private static void ValidateControlCommandName(string commandName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        if (!ServerCommandNames.HasReservedPrefix(commandName))
        {
            throw new ArgumentException("Control command names must use the Server. prefix.", nameof(commandName));
        }
    }

    public int ThreadId => _threadId;

    public ISecondaryRouter SecondaryRouter => _secondaryRouter;

    public bool IsSealedByTickMarker => !_state.AcceptsClientMessages;

    public bool IsShutdownCompleted => Volatile.Read(ref _cycleInProgress) == 0 && _state.IsShutdownCompleted;

    public bool HasReadyWork => _scheduler.HasReadyCommands;

    public WorkerCycleResult ExecuteCycle(DateTimeOffset currentTime)
    {
        Volatile.Write(ref _cycleInProgress, 1);
        try
        {
            var incomingMessages = _inputQueue.DrainAllAvailable();
            var cycleResult = RouteAndDispatch(incomingMessages, currentTime);
            _outgoingTransfers.TransferReadyGames();
            PruneExpiredProxies(currentTime);
            _state.FinishCycle(this);
            return cycleResult;
        }
        finally
        {
            Volatile.Write(ref _cycleInProgress, 0);
        }
    }

    public WorkerCycleResult RouteAndDispatch(IReadOnlyList<InboundMessage> incomingMessages, DateTimeOffset currentTime)
    {
        ArgumentNullException.ThrowIfNull(incomingMessages);

        int routedCount = 0;
        foreach (var message in incomingMessages)
        {
            if (TryRouteMessage(message))
            {
                routedCount++;
            }
        }
        int rejectedCount = incomingMessages.Count - routedCount;

        var scheduleOutcome = _scheduler.ScheduleCycle(currentTime);

        foreach (var gameId in scheduleOutcome.TerminatedGameIds)
        {
            _secondaryRouter.RemoveRecipient(gameId);
        }

        return new WorkerCycleResult(
            routedCount,
            rejectedCount,
            scheduleOutcome.DispatchedCommandCount,
            scheduleOutcome.FailedCommandCount,
            scheduleOutcome.TerminatedGameIds);
    }

    private bool RouteOneMessage(InboundMessage message)
    {
        if (message.CommandName == ServerCommandNames.Resume && _outgoingTransfers.TryBuffer(message) is { } buffered)
        {
            return buffered;
        }

        var handler = _controlHandlers.GetValueOrDefault(message.CommandName)
            ?? TryResolveDynamicControlHandler(message.CommandName);

        if (handler is not null)
        {
            return handler(message);
        }

        if (message.IsForwardedFromMigration)
        {
            return _outgoingTransfers.TryBuffer(message) ?? RouteTransferredCommand(message);
        }

        return _state.RouteClientMessage(this, message);
    }

    private bool RouteTransferredCommand(InboundMessage message)
    {
        var routed = _secondaryRouter.RouteMessage(message);
        if (routed && _secondaryRouter.FindLocalGame(message.GameId) is { } game)
        {
            _state.OnGameRestored(this, game);
        }
        return routed;
    }

    private static Func<InboundMessage, bool>? TryResolveDynamicControlHandler(string commandName)
    {
        if (!ServerCommandNames.HasReservedPrefix(commandName))
        {
            return null;
        }

        return global::Game.IoC.OptionalIocDependency.Resolve<Func<InboundMessage, bool>>($"Server.ControlHandler.{commandName}");
    }

    private bool TryRouteMessage(InboundMessage message)
    {
        var receipt = message.TransferReceipt;
        if (receipt?.IsAccepted == true)
        {
            return true;
        }

        try
        {
            var accepted = RouteOneMessage(message);
            receipt?.Complete(accepted);
            return accepted;
        }
        catch (Exception exception)
        {
            receipt?.Complete(false);
            global::Game.OperationFailures.Record("message.route", exception, message.GameId);
            return false;
        }
    }

    private bool HandleResumeMessage(InboundMessage message)
    {
        var targetGame = _scheduler.FindGame(message.GameId);
        if (targetGame is null)
        {
            return _secondaryRouter.FindRecipient(message.GameId)?.RouteMessage(message, () => false) ?? false;
        }

        targetGame.HandleResume();
        _scheduler.NotifyCommandsQueued(targetGame);
        _state.OnGameRestored(this, targetGame);
        return true;
    }

    private bool HandleTickMarkerMessage(InboundMessage message)
    {
        try
        {
            using var argumentsDocument = JsonDocument.Parse(message.CommandArguments);
            var hasGameId = argumentsDocument.RootElement.TryGetProperty("gameId", out var gameIdElement);

            return hasGameId
                ? HandleIndividualTickMarker(gameIdElement)
                : HandleGlobalTickMarker();
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool HandleIndividualTickMarker(JsonElement gameIdElement)
    {
        var targetGame = _scheduler.FindGame(gameIdElement.GetString()
            ?? throw new JsonException("Tick marker gameId must be a string."));

        if (targetGame is not null)
        {
            EnqueueTickMarkerAndNotify(targetGame);
        }
        return true;
    }

    private void EnqueueTickMarkerAndNotify(Game targetGame)
    {
        targetGame.CommandQueue.EnqueueTickMarker(new EmptyCommand());
        _scheduler.NotifyCommandsQueued(targetGame);
    }

    private bool HandleGlobalTickMarker()
    {
        _state.BeginShutdown(this);
        return true;
    }

    private void SealGameQueues()
    {
        foreach (var game in _secondaryRouter.LocalGames)
        {
            EnqueueTickMarkerAndNotify(game);
        }
    }

    private bool HandleMigrateOutMessage(InboundMessage message)
    {
        try
        {
            using var argumentsDocument = JsonDocument.Parse(message.CommandArguments);
            var targetThreadId = argumentsDocument.RootElement.GetProperty("targetThreadId").GetInt32();
            return targetThreadId != _threadId
                && _outgoingTransfers.TryBegin(message.GameId, targetThreadId, message.PublishTransferRoute);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or FormatException)
        {
            return false;
        }
    }

    private bool HandleMigrateInMessage(InboundMessage message)
    {
        try
        {
            var snapshot = _supportServices.SnapshotCodec.Deserialize(message.CommandArguments);
            if (!string.Equals(snapshot.GameId, message.GameId, StringComparison.Ordinal))
            {
                return false;
            }

            return _secondaryRouter.FindRecipient(snapshot.GameId) is not null
                ? MergeIntoExistingGame(snapshot)
                : RestoreFreshMigratedGame(snapshot);
        }
        catch (Exception exception) when (exception is ArgumentException or JsonException or KeyNotFoundException)
        {
            return false;
        }
    }

    private bool MergeIntoExistingGame(GameSnapshot snapshot)
    {
        var existingGame = _secondaryRouter.FindLocalGame(snapshot.GameId);
        if (existingGame is null || _snapshotService is not IGameSnapshotMerger merger)
        {
            return false;
        }

        merger.MergeInto(existingGame, snapshot);
        _scheduler.NotifyCommandsQueued(existingGame);
        return true;
    }

    private bool RestoreFreshMigratedGame(GameSnapshot snapshot)
    {
        var restoredGame = _snapshotService.RestoreGame(snapshot);
        _scheduler.Register(restoredGame);
        try
        {
            _secondaryRouter.RegisterGame(restoredGame);
            _state.OnGameRestored(this, restoredGame);
        }
        catch
        {
            _secondaryRouter.RemoveRecipient(snapshot.GameId);
            _scheduler.Unregister(snapshot.GameId, GameTerminationReason.GameTransferred);
            throw;
        }
        return true;
    }

    public bool WaitForIncomingMessage(TimeSpan waitTimeout, CancellationToken cancellationToken)
    {
        return _inputQueue.WaitForMessage(waitTimeout, cancellationToken);
    }

    public void MigrateOutGame(string gameId, int targetThreadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentOutOfRangeException.ThrowIfNegative(targetThreadId, nameof(targetThreadId));

        if (targetThreadId == _threadId)
        {
            throw new ArgumentException("Migration requires distinct source and target workers.", nameof(targetThreadId));
        }

        var migratingGame = _scheduler.FindGame(gameId)
            ?? throw new KeyNotFoundException($"Game '{gameId}' is not found on worker thread {_threadId}.");

        _outgoingTransfers.Transfer(migratingGame, targetThreadId);
    }

    private void PruneExpiredProxies(DateTimeOffset currentTime)
    {
        var expiredRecipients = _secondaryRouter.Recipients
            .OfType<IExpiringGameRecipient>()
            .Where(recipient => recipient.HasExpired(currentTime))
            .ToList();

        foreach (var recipient in expiredRecipients)
        {
            _secondaryRouter.RemoveRecipient(recipient.GameId);
        }
    }

    private bool TrySaveFinalSnapshots()
    {
        if (HasUnfinishedGameWork())
        {
            return false;
        }

        var snapshots = _secondaryRouter.LocalGames.Select(_snapshotService.CaptureSnapshot).ToArray();
        foreach (var snapshot in snapshots)
        {
            _supportServices.SnapshotStore.Save(snapshot);
        }

        return true;
    }

    private bool HasUnfinishedGameWork()
    {
        return _outgoingTransfers.HasPendingTransfers
            || _secondaryRouter.LocalGames.Any(game => game.HasUnfinishedShutdownWork);
    }

    private abstract class WorkerState
    {
        public virtual bool AcceptsClientMessages => false;

        public virtual bool IsShutdownCompleted => false;

        public virtual bool RouteClientMessage(GameWorker worker, InboundMessage message) => false;

        public virtual void BeginShutdown(GameWorker worker) { }

        public virtual void OnGameRestored(GameWorker worker, Game game) { }

        public virtual void FinishCycle(GameWorker worker) { }
    }

    private sealed class AcceptingState : WorkerState
    {
        public override bool AcceptsClientMessages => true;

        public override bool RouteClientMessage(GameWorker worker, InboundMessage message) =>
            worker._outgoingTransfers.TryBuffer(message)
            ?? worker._secondaryRouter.RouteMessage(message);

        public override void BeginShutdown(GameWorker worker)
        {
            worker._state = new DrainingState();
            worker.SealGameQueues();
        }
    }

    private sealed class DrainingState : WorkerState
    {
        public override void BeginShutdown(GameWorker worker) => worker.SealGameQueues();

        public override void OnGameRestored(GameWorker worker, Game game) =>
            worker.EnqueueTickMarkerAndNotify(game);

        public override void FinishCycle(GameWorker worker)
        {
            if (worker.TrySaveFinalSnapshots())
            {
                worker._state = new CompletedState();
            }
        }
    }

    private sealed class CompletedState : WorkerState
    {
        public override bool IsShutdownCompleted => true;

        public override void OnGameRestored(GameWorker worker, Game game)
        {
            var draining = new DrainingState();
            worker._state = draining;
            draining.OnGameRestored(worker, game);
        }
    }
}
