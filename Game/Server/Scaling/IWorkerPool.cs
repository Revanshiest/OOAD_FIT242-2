namespace GameServer.Scaling;

using GameServer.Games;
using GameServer.Messaging;
using GameServer.Resharding;

public interface IWorkerPool : ITransitResolver, IWorkerMessagePoster
{
    int WorkerCount { get; }

    int StartWorker();

    void StartRestoredWorkers(int workerCount, IReadOnlyList<GameSnapshot> snapshots);

    void StopWorker(int threadId);

    void StopAll();

    bool IsWorkerDrained(int threadId);

    IScope? TryGetGameScope(int threadId, string gameId);

    IReadOnlyList<WorkerStatistics> CollectStatistics();

    void AttachRouter(IWorkerTopologyObserver observer);

    void ScaleDownWorker(int sourceThreadId, int targetThreadId, IGameMigrationCoordinator coordinator);
}

