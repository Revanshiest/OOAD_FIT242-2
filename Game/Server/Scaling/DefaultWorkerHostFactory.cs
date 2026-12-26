namespace GameServer.Scaling;

using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;

public sealed class DefaultWorkerHostFactory(IGameSnapshotService? snapshots = null) : IWorkerHostFactory
{
    public WorkerCell CreateWorkerCell(int threadId, WorkerHostConfiguration configuration)
    {
        var settings = configuration.Settings;
        var inputQueue = new BoundedMessageQueue<InboundMessage>(WorkerPool.DefaultInputQueueCapacity);
        var scheduler = new PriorityRoundRobinScheduler(
            settings,
            new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond),
            configuration.TerminationObserver);
        var router = new SecondaryRouter(
            scheduler, configuration.CommandDeserializer, configuration.GameFactory, settings, configuration.TimeProvider);
        var snapshotService = snapshots ?? new GameSnapshotService(new CommandSnapshotRegistry(configuration.TimeProvider, configuration.CommandDeserializer));
        var worker = new GameWorker(threadId, inputQueue, router, scheduler, snapshotService, configuration.Services);
        var workerHost = new WorkerThreadHost(threadId, worker, inputQueue, configuration.TimeProvider);

        return new WorkerCell(workerHost, scheduler, inputQueue);
    }
}
