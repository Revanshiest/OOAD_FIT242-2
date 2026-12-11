namespace GameServer.Lifecycle;

using GameServer.Endpoint;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Scaling;

public sealed class ServerShutdownCoordinator : IServerShutdownCoordinator
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(5);
    private readonly IWorkerPool _workerPool;
    private readonly ISnapshotStore _snapshotStore;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _softStopTimeout;
    private readonly IEndpoint? _endpoint;
    private readonly ISnapshotCodec _snapshotCodec;

    public ServerShutdownCoordinator(
        IWorkerPool workerPool,
        ISnapshotStore snapshotStore,
        TimeProvider timeProvider,
        TimeSpan softStopTimeout)
        : this(workerPool, snapshotStore, timeProvider, softStopTimeout, null)
    {
    }

    public ServerShutdownCoordinator(
        IWorkerPool workerPool,
        ISnapshotStore snapshotStore,
        TimeProvider timeProvider,
        TimeSpan softStopTimeout,
        IEndpoint? endpoint,
        ISnapshotCodec? snapshotCodec = null)
    {
        ArgumentNullException.ThrowIfNull(workerPool);
        ArgumentNullException.ThrowIfNull(snapshotStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(softStopTimeout, TimeSpan.Zero, nameof(softStopTimeout));

        _workerPool = workerPool;
        _snapshotStore = snapshotStore;
        _timeProvider = timeProvider;
        _softStopTimeout = softStopTimeout;
        _endpoint = endpoint;
        _snapshotCodec = snapshotCodec ?? new JsonServerSnapshotCodec();
    }

    public void SealAcceptance()
    {
        _endpoint?.SealAcceptance();
    }

    public ServerShutdownResult SoftStop()
    {
        _endpoint?.SealAcceptance();
        var started = _timeProvider.GetTimestamp();
        var waitingForSeal = _workerPool.CollectStatistics().Select(worker => worker.ThreadId).ToHashSet();
        try
        {
            do
            {
                RequestWorkersSeal(waitingForSeal);
                if (waitingForSeal.Count == 0 && AreAllWorkersDrained())
                {
                    return new ServerShutdownResult(true, _snapshotStore.SavedSnapshotCount);
                }

                Thread.Sleep(PollInterval);
            }
            while (_timeProvider.GetElapsedTime(started) < _softStopTimeout);

            return new ServerShutdownResult(false, _snapshotStore.SavedSnapshotCount);
        }
        finally
        {
            _workerPool.StopAll();
        }
    }

    public ServerShutdownResult HardStop()
    {
        _endpoint?.SealAcceptance();
        _workerPool.StopAll();

        return new ServerShutdownResult(false, _snapshotStore.SavedSnapshotCount);
    }

    public ServerShutdownResult Restart()
    {
        int workerCount = Math.Max(1, _workerPool.WorkerCount);
        var stopResult = SoftStop();
        if (!stopResult.CompletedGracefully)
        {
            return stopResult;
        }

        try
        {
            var threadIds = Enumerable.Range(0, workerCount).Select(_ => _workerPool.StartWorker()).ToArray();
            var restorations = _snapshotStore.LoadAll()
                .Select((snapshot, index) => (Snapshot: snapshot, ThreadId: threadIds[index % threadIds.Length]));
            foreach (var (snapshot, threadId) in restorations)
            {
                RestoreOnWorker(snapshot, threadId);
            }

            _endpoint?.ResumeAcceptance();
            return stopResult;
        }
        catch
        {
            _workerPool.StopAll();
            throw;
        }
    }

    private void RestoreOnWorker(GameSnapshot snapshot, int threadId)
    {
        var receipt = new TransferReceipt();
        var request = new InboundMessage(
            threadId, snapshot.GameId, "system", ServerCommandNames.MigrateIn, _snapshotCodec.Serialize(snapshot))
        {
            TransferReceipt = receipt
        };
        var started = _timeProvider.GetTimestamp();
        while (!_workerPool.TryPost(threadId, request))
        {
            WaitForRestoreProgress(started, snapshot.GameId);
        }

        while (!receipt.IsAccepted)
        {
            if (receipt.IsRejected)
            {
                throw new InvalidOperationException($"Worker rejected snapshot restoration: gameId={snapshot.GameId}.");
            }
            WaitForRestoreProgress(started, snapshot.GameId);
        }

        (_workerPool as IGameRoutePublisher)?.PublishRoute(snapshot.GameId, threadId);
    }

    private void WaitForRestoreProgress(long started, string gameId)
    {
        if (_timeProvider.GetElapsedTime(started) >= _softStopTimeout)
        {
            throw new TimeoutException($"Snapshot restoration timed out: gameId={gameId}.");
        }
        Thread.Sleep(PollInterval);
    }

    private void RequestWorkersSeal(HashSet<int> waitingForSeal)
    {
        foreach (var threadId in waitingForSeal.ToArray())
        {
            if (_workerPool.TryPost(threadId, new InboundMessage(
                threadId, string.Empty, "system", ServerCommandNames.TickMarker, "{}")))
            {
                waitingForSeal.Remove(threadId);
            }
        }
    }

    private bool AreAllWorkersDrained()
    {
        return _workerPool
            .CollectStatistics()
            .All(statistics => _workerPool.IsWorkerDrained(statistics.ThreadId));
    }
}
