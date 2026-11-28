namespace GameServer.Scaling;

using System.Collections.Concurrent;
using System.Diagnostics;
using GameServer.Games;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;

public sealed record WorkerStatistics(
    int ThreadId,
    int GameCount,
    int PendingInputMessages,
    int TotalQueuedCommandCount);

public sealed class WorkerPool : IWorkerPool
{
    public const int DefaultInputQueueCapacity = 65536;
    private static readonly TimeSpan StopJoinTimeout = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<int, WorkerCell> _cellsByThreadId = new();
    private readonly List<IWorkerTopologyObserver> _topologyObservers = new();
    private readonly object _topologyLock = new();
    private readonly GameWorkerSettings _settings;
    private readonly TimeProvider _timeProvider;
    private readonly IGameTerminationObserver _terminationObserver;
    private readonly IServerCommandDeserializer _commandDeserializer;
    private readonly IGameFactory _gameFactory;
    private readonly ISnapshotCodec _snapshotCodec;
    private readonly ITransitOverflowSink _overflowSink;
    private readonly ISnapshotStore _snapshotStore;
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

        _settings = settings;
        _timeProvider = timeProvider;
        _terminationObserver = terminationObserver;
        _commandDeserializer = commandDeserializer;
        _gameFactory = gameFactory;
        _snapshotCodec = snapshotCodec;
        _overflowSink = overflowSink;
        _snapshotStore = snapshotStore;
        _workerHostFactory = workerHostFactory;
    }

    public int WorkerCount => _cellsByThreadId.Count;

    public int StartWorker()
    {
        var cell = CreateWorkerCell();
        StartCells([cell]);
        return cell.WorkerHost.ThreadId;
    }

    public void StartRestoredWorkers(int workerCount, IReadOnlyList<GameSnapshot> snapshots)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workerCount);
        ArgumentNullException.ThrowIfNull(snapshots);
        if (WorkerCount != 0)
        {
            throw new InvalidOperationException("Checkpoint recovery requires an empty worker pool.");
        }

        if (snapshots.Count > (long)workerCount * _settings.MaxActiveGames)
        {
            throw new InvalidOperationException("The checkpoint exceeds the game capacity of the worker pool.");
        }

        var cells = Enumerable.Range(0, workerCount).Select(_ => CreateWorkerCell()).ToArray();
        var assignments = snapshots.Select((snapshot, index) => (Snapshot: snapshot, Cell: cells[index % workerCount])).ToArray();
        foreach (var (snapshot, cell) in assignments)
        {
            cell.Worker.RestoreSnapshot(snapshot);
        }

        StartCells(cells);
    }

    private WorkerCell CreateWorkerCell()
    {
        return _workerHostFactory.CreateWorkerCell(
            Interlocked.Increment(ref _nextThreadId) - 1,
            _settings,
            _timeProvider,
            _terminationObserver,
            _commandDeserializer,
            _gameFactory,
            _snapshotCodec,
            this,
            _overflowSink,
            _snapshotStore);
    }

    private void StartCells(IReadOnlyList<WorkerCell> cells)
    {
        (_overflowSink as BackupTransitThread)?.Start();
        lock (_topologyLock)
        {
            foreach (var cell in cells)
            {
                var threadId = cell.WorkerHost.ThreadId;
                _cellsByThreadId[threadId] = cell;
                var gameIds = cell.Scheduler.RegisteredGameIds;
                foreach (var observer in _topologyObservers)
                {
                    observer.WorkerRegistered(threadId, cell.InputQueue, gameIds);
                }
            }

            foreach (var cell in cells)
            {
                cell.WorkerHost.Start();
            }
        }
    }

    public void AttachRouter(IWorkerTopologyObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);

        lock (_topologyLock)
        {
            if (_topologyObservers.Contains(observer))
            {
                return;
            }

            foreach (var (threadId, cell) in _cellsByThreadId)
            {
                observer.WorkerRegistered(threadId, cell.InputQueue, cell.Scheduler.RegisteredGameIds);
            }

            _topologyObservers.Add(observer);
        }
    }

    public void ScaleDownWorker(int sourceThreadId, int targetThreadId, IGameMigrationCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);

        var sourceCell = _cellsByThreadId.GetValueOrDefault(sourceThreadId)
            ?? throw new KeyNotFoundException($"Worker '{sourceThreadId}' is not running in the pool.");

        _ = _cellsByThreadId.ContainsKey(targetThreadId)
            ? 0
            : throw new KeyNotFoundException($"Target worker '{targetThreadId}' is not running in the pool.");

        foreach (var gameId in sourceCell.Scheduler.RegisteredGameIds)
        {
            coordinator.BeginThreadMigration(new GameMigrationRequest(gameId, sourceThreadId, targetThreadId));
        }
    }

    public void StopWorker(int threadId)
    {
        var cell = DetachWorker(threadId);
        cell.WorkerHost.Stop();
        _ = cell.WorkerHost.Join(StopJoinTimeout);
    }

    private WorkerCell DetachWorker(int threadId)
    {
        lock (_topologyLock)
        {
            if (!_cellsByThreadId.TryRemove(threadId, out var removedCell))
            {
                throw new KeyNotFoundException($"Worker '{threadId}' is not running in the pool.");
            }

            foreach (var observer in _topologyObservers)
            {
                observer.WorkerUnregistered(threadId);
            }

            return removedCell;
        }
    }

    public void StopAll()
    {
        var cells = _cellsByThreadId.Keys.Select(DetachWorker).ToArray();
        foreach (var cell in cells)
        {
            cell.WorkerHost.Stop();
        }

        (_overflowSink as BackupTransitThread)?.Stop();
        var stopTimer = Stopwatch.StartNew();
        foreach (var cell in cells)
        {
            var remaining = StopJoinTimeout - stopTimer.Elapsed;
            _ = cell.WorkerHost.Join(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        }
    }

    public bool TryPost(int threadId, InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var targetCell = _cellsByThreadId.GetValueOrDefault(threadId);
        return targetCell is not null && targetCell.InputQueue.TryWrite(message);
    }

    public IScope? TryGetGameScope(int threadId, string gameId)
    {
        return _cellsByThreadId.TryGetValue(threadId, out var cell)
            ? cell.Scheduler.FindGame(gameId)?.Scope
            : null;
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
}
