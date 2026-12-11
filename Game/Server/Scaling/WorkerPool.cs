namespace GameServer.Scaling;

using System.Collections.Concurrent;
using GameServer.Games;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Workers;

public sealed class WorkerPool : IWorkerPool, IGameRoutePublisher
{
    public const int DefaultInputQueueCapacity = 65536;

    private readonly ConcurrentDictionary<int, WorkerCell> _cellsByThreadId = new();
    private readonly List<PrimaryRouter> _attachedRouters = new();
    private readonly object _routerLock = new();
    private readonly WorkerHostConfiguration _configuration;
    private readonly ITransitOverflowLifecycle? _overflowLifecycle;
    private readonly IWorkerHostFactory _workerHostFactory;
    private int _nextThreadId;

    public WorkerPool(
        GameWorkerSettings settings,
        TimeProvider timeProvider,
        IGameTerminationObserver terminationObserver,
        IServerCommandDeserializer commandDeserializer,
        IGameFactory gameFactory,
        ISnapshotCodec snapshotCodec,
        ITransitOverflowSink overflowSink,
        ISnapshotStore snapshotStore)
        : this(
            settings,
            timeProvider,
            terminationObserver,
            commandDeserializer,
            gameFactory,
            snapshotCodec,
            overflowSink,
            snapshotStore,
            new DefaultWorkerHostFactory())
    {
    }

    public WorkerPool(
        GameWorkerSettings settings,
        TimeProvider timeProvider,
        IGameTerminationObserver terminationObserver,
        IServerCommandDeserializer commandDeserializer,
        IGameFactory gameFactory,
        ISnapshotCodec snapshotCodec,
        ITransitOverflowSink overflowSink,
        ISnapshotStore snapshotStore,
        IWorkerHostFactory workerHostFactory)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(terminationObserver);
        ArgumentNullException.ThrowIfNull(commandDeserializer);
        ArgumentNullException.ThrowIfNull(gameFactory);
        ArgumentNullException.ThrowIfNull(snapshotCodec);
        ArgumentNullException.ThrowIfNull(overflowSink);
        ArgumentNullException.ThrowIfNull(snapshotStore);
        ArgumentNullException.ThrowIfNull(workerHostFactory);

        var services = new GameWorkerSupportServices(snapshotCodec, this, overflowSink, snapshotStore);
        _configuration = new WorkerHostConfiguration(
            settings, timeProvider, terminationObserver, commandDeserializer, gameFactory, services);
        _overflowLifecycle = overflowSink as ITransitOverflowLifecycle;
        _workerHostFactory = workerHostFactory;
    }

    public int WorkerCount => _cellsByThreadId.Count;

    public int StartWorker()
    {
        var threadId = Interlocked.Increment(ref _nextThreadId) - 1;
        var cell = _workerHostFactory.CreateWorkerCell(threadId, _configuration);
        lock (_routerLock)
        {
            try
            {
                _overflowLifecycle?.Start();
                cell.WorkerHost.Start();
                _cellsByThreadId[threadId] = cell;

                foreach (var router in _attachedRouters)
                {
                    router.RegisterWorker(threadId, cell.InputQueue);
                }
            }
            catch
            {
                _cellsByThreadId.TryRemove(threadId, out _);
                UnregisterRouters(threadId);
                StopHost(cell.WorkerHost);
                throw;
            }
        }

        return threadId;
    }

    public void AttachRouter(PrimaryRouter router)
    {
        ArgumentNullException.ThrowIfNull(router);

        lock (_routerLock)
        {
            _attachedRouters.Add(router);
            foreach (var (threadId, cell) in _cellsByThreadId)
            {
                router.RegisterWorker(threadId, cell.InputQueue);
            }
        }
    }

    public void ScaleDownWorker(int sourceThreadId, int targetThreadId, IGameMigrationCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        var sourceCell = _cellsByThreadId.GetValueOrDefault(sourceThreadId)
            ?? throw new KeyNotFoundException($"Worker '{sourceThreadId}' is not running in the pool.");

        if (!_cellsByThreadId.ContainsKey(targetThreadId))
        {
            throw new KeyNotFoundException($"Target worker '{targetThreadId}' is not running in the pool.");
        }

        foreach (var gameId in sourceCell.Scheduler.RegisteredGameIds)
        {
            coordinator.BeginThreadMigration(new GameMigrationRequest(gameId, sourceThreadId, targetThreadId));
        }
    }

    public void StopWorker(int threadId)
    {
        var cell = _cellsByThreadId.GetValueOrDefault(threadId)
            ?? throw new KeyNotFoundException($"Worker '{threadId}' is not running in the pool.");

        if (!IsWorkerDrained(threadId) && (cell.Scheduler.RegisteredGameCount > 0 || cell.InputQueue.PendingCount > 0))
        {
            throw new InvalidOperationException($"Worker still owns games or queued messages: threadId={threadId}.");
        }

        StopRegisteredWorker(threadId);
    }

    private void StopRegisteredWorker(int threadId)
    {
        if (!_cellsByThreadId.TryRemove(threadId, out var removedCell))
        {
            throw new KeyNotFoundException($"Worker '{threadId}' is not running in the pool.");
        }

        try
        {
            lock (_routerLock)
            {
                UnregisterRouters(threadId);
            }
        }
        finally
        {
            StopHost(removedCell.WorkerHost);
        }
    }

    private void UnregisterRouters(int threadId)
    {
        foreach (var router in _attachedRouters)
        {
            router.UnregisterWorker(threadId);
        }
    }

    private static void StopHost(IWorkerThreadHost workerHost)
    {
        try
        {
            workerHost.Stop();
            workerHost.Join();
        }
        finally
        {
            (workerHost as IDisposable)?.Dispose();
        }
    }

    public void StopAll()
    {
        var failures = new List<Exception>();
        foreach (var threadId in _cellsByThreadId.Keys)
        {
            try
            {
                StopRegisteredWorker(threadId);
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }

        try
        {
            _overflowLifecycle?.Stop();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("One or more worker resources could not be stopped.", failures);
        }
    }

    public bool TryPost(int threadId, InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var targetCell = _cellsByThreadId.GetValueOrDefault(threadId);
        return targetCell?.InputQueue.TryWrite(message) ?? false;
    }

    public IReadOnlyGameScope? TryGetGameScope(int threadId, string gameId)
    {
        var game = _cellsByThreadId.GetValueOrDefault(threadId)?.Scheduler.FindGame(gameId);
        return game is null ? null : new DiagnosticGameScope(game.Scope);
    }

    private sealed class DiagnosticGameScope(IReadOnlyGameScope scope) : IReadOnlyGameScope
    {
        public IReadOnlyCollection<string> ItemIds => scope.ItemIds;

        public bool Contains(string itemId) => scope.Contains(itemId);

        public IReadOnlyGameItem GetItem(string itemId)
        {
            var item = scope.GetItem(itemId);
            return new ReadOnlyGameItem(item.PropertyNames.ToDictionary(name => name, item.GetProperty));
        }
    }

    public IReadOnlyList<WorkerStatistics> CollectStatistics()
    {
        return _cellsByThreadId.Values
            .Select(cell => new WorkerStatistics(
                cell.WorkerHost.ThreadId,
                cell.Scheduler.RegisteredGameCount,
                cell.InputQueue.PendingCount,
                cell.Scheduler.TotalQueuedCommandCount))
            .ToList();
    }

    public bool IsWorkerDrained(int threadId)
    {
        var targetCell = _cellsByThreadId.GetValueOrDefault(threadId);
        return targetCell is not null
            && targetCell.InputQueue.PendingCount == 0
            && targetCell.WorkerHost.IsShutdownCompleted;
    }

    public IMessageQueueWriter<InboundMessage> ResolveWriter(int threadId)
    {
        var targetCell = _cellsByThreadId.GetValueOrDefault(threadId);
        return targetCell?.InputQueue
            ?? throw new KeyNotFoundException($"Worker '{threadId}' is not present in the worker pool.");
    }

    public void PublishRoute(string gameId, int threadId)
    {
        lock (_routerLock)
        {
            foreach (var router in _attachedRouters)
            {
                router.ReshardingTable.SetRoute(gameId, threadId);
            }
        }
    }
}
