namespace GameServer.Lifecycle;

using GameServer.Endpoint;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Scaling;

public sealed record ServerShutdownResult(bool CompletedGracefully, int SavedSnapshotCount);

public sealed class ServerShutdownCoordinator : IServerShutdownCoordinator
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(5);
    private readonly IWorkerPool _workerPool;
    private readonly ISnapshotStore _snapshotStore;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _softStopTimeout;
    private readonly IEndpoint? _endpoint;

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
        IEndpoint? endpoint)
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
    }

    public void SealAcceptance()
    {
        _endpoint?.SealAcceptance();
    }

    public ServerShutdownResult SoftStop()
    {
        _endpoint?.SealAcceptance();
        _snapshotStore.Clear();

        var shutdownStartedAt = _timeProvider.GetTimestamp();
        var workerIds = _workerPool.CollectStatistics().Select(statistics => statistics.ThreadId).ToArray();
        var awaitingTick = workerIds;

        while (_timeProvider.GetElapsedTime(shutdownStartedAt) < _softStopTimeout)
        {
            awaitingTick = awaitingTick.Where(threadId => !TrySealWorker(threadId)).ToArray();
            if (awaitingTick.Length == 0 && workerIds.All(_workerPool.IsWorkerDrained))
            {
                break;
            }

            Thread.Sleep(PollInterval);
        }

        var completedGracefully = awaitingTick.Length == 0 && workerIds.All(_workerPool.IsWorkerDrained);
        _workerPool.StopAll();

        return new ServerShutdownResult(completedGracefully, _snapshotStore.SavedSnapshotCount);
    }

    public ServerShutdownResult HardStop()
    {
        _endpoint?.SealAcceptance();
        _workerPool.StopAll();

        return new ServerShutdownResult(false, _snapshotStore.SavedSnapshotCount);
    }

    public ServerShutdownResult Restart()
    {
        var workerCount = _workerPool.WorkerCount;
        var stopResult = SoftStop();
        if (stopResult.CompletedGracefully)
        {
            _workerPool.StartRestoredWorkers(Math.Max(1, workerCount), _snapshotStore.LoadAll());
            _endpoint?.ResumeAcceptance();
        }

        return stopResult;
    }

    private bool TrySealWorker(int threadId)
    {
        return _workerPool.TryPost(threadId, new InboundMessage(threadId, string.Empty, "system", ServerCommandNames.TickMarker, "{}"));
    }
}
