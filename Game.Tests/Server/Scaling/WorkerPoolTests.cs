namespace Game.Tests.Server.Scaling;

using GameServer.Games.Pipeline;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Scaling;
using GameServer.Workers;
using Game.Tests.Server.Resharding;

public class WorkerPoolTests
{
    private static readonly DateTimeOffset TestTimestamp = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly RecordingOverflowSink _overflowSink = new();
    private readonly InMemorySnapshotStore _snapshotStore = new();

    [Fact]
    public void StartWorker_RegistersWorker_AndCollectsStatistics()
    {
        var workerPool = CreateWorkerPool();

        var threadId = workerPool.StartWorker();

        Assert.Equal(0, threadId);
        Assert.Equal(1, workerPool.WorkerCount);
        Assert.Equal(new[] { new WorkerStatistics(0, 0, 0, 0) }, workerPool.CollectStatistics());
        workerPool.StopAll();
    }

    [Fact]
    public void StartWorker_AssignsSequentialThreadIdentifiers()
    {
        var workerPool = CreateWorkerPool();

        var firstThreadId = workerPool.StartWorker();
        var secondThreadId = workerPool.StartWorker();

        Assert.Equal(0, firstThreadId);
        Assert.Equal(1, secondThreadId);
        workerPool.StopAll();
    }

    [Fact]
    public void TryPost_ReturnsFalse_ForUnknownWorker()
    {
        var workerPool = CreateWorkerPool();

        var messagePosted = workerPool.TryPost(9, MoveMessage("game-1", "ship1"));

        Assert.False(messagePosted);
    }

    [Fact]
    public void ResolveWriter_ThrowsKeyNotFoundException_ForUnknownWorker()
    {
        var workerPool = CreateWorkerPool();

        Assert.Throws<KeyNotFoundException>(() => workerPool.ResolveWriter(9));
    }

    [Fact]
    public void StopWorker_RemovesWorker_AndRejectsRepeatedStop()
    {
        var workerPool = CreateWorkerPool();
        var threadId = workerPool.StartWorker();

        workerPool.StopWorker(threadId);

        Assert.Equal(0, workerPool.WorkerCount);
        Assert.Throws<KeyNotFoundException>(() => workerPool.StopWorker(threadId));
    }

    [Fact]
    public void StartedWorkers_ExecuteClientCommands_AndReshardingTableStaysConsistentAfterMigration()
    {
        var workerPool = CreateWorkerPool();
        workerPool.StartWorker();
        workerPool.StartWorker();
        var reshardingTable = new ReshardingTable(2);
        var migrationCoordinator = new GameMigrationCoordinator(reshardingTable, workerPool);

        workerPool.TryPost(0, CreateItemMessage("game-1", "ship1", "Ship", new[] { 1, 2 }, new[] { 3, 4 }));
        var gameCreated = ConditionWaiter.WaitUntil(() =>
            workerPool.TryGetGameScope(0, "game-1")?.Contains("ship1") == true);

        migrationCoordinator.BeginThreadMigration(new GameMigrationRequest("game-1", 0, 1));
        var gameMigrated = ConditionWaiter.WaitUntil(() =>
            workerPool.TryGetGameScope(0, "game-1") is null
            && workerPool.TryGetGameScope(1, "game-1")?.Contains("ship1") == true);

        workerPool.TryPost(0, MoveMessage("game-1", "ship1"));
        var lateMessageForwardedThroughProxy = ConditionWaiter.WaitUntil(() =>
            workerPool.TryGetGameScope(1, "game-1")?.GetItem("ship1").GetProperty(GameItemProperty.Position)
            is Vector { } movedPosition
            && movedPosition.Equals(new Vector(new[] { 4, 6 })));

        workerPool.StopAll();

        Assert.True(gameCreated);
        Assert.True(gameMigrated);
        Assert.True(lateMessageForwardedThroughProxy);
        Assert.Equal(1, reshardingTable.ResolveRoute("game-1"));
    }

    private static InboundMessage CreateItemMessage(
        string gameId,
        string itemId,
        string domainType,
        int[] position,
        int[] speed)
    {
        var arguments = $$"""{"itemId":"{{itemId}}","type":"{{domainType}}","position":[{{position[0]}},{{position[1]}}],"speed":[{{speed[0]}},{{speed[1]}}]}""";

        return new InboundMessage(0, gameId, "token", ServerCommandNames.CreateItem, arguments);
    }

    private static InboundMessage MoveMessage(string gameId, string itemId)
    {
        return new InboundMessage(0, gameId, "token", ServerCommandNames.Move, $$"""{"itemId":"{{itemId}}"}""");
    }

    [Fact]
    public void WorkerPool_AttachRouter_AutomaticallyRegistersDynamicallyStartedWorkers()
    {
        var workerPool = CreateWorkerPool();
        var initialThread = workerPool.StartWorker();
        var reshardingTable = new ReshardingTable(1);
        var primaryRouter = new PrimaryRouter([workerPool.ResolveWriter(initialThread)], reshardingTable);

        workerPool.AttachRouter(primaryRouter);
        Assert.Equal(1, primaryRouter.WorkerCount);

        var secondThread = workerPool.StartWorker();

        Assert.Equal(2, primaryRouter.WorkerCount);
        Assert.Equal(2, reshardingTable.ThreadCount);

        workerPool.StopWorker(secondThread);
        Assert.Equal(1, primaryRouter.WorkerCount);
        Assert.Equal(initialThread, primaryRouter.ResolveTarget(secondThread, "game-remaining").ThreadId);

        workerPool.StopAll();
    }

    [Fact]
    public void WorkerPool_ScaleDownWorker_InitiatesMigrationOfAllActiveGames()
    {
        var workerPool = CreateWorkerPool();
        var worker0 = workerPool.StartWorker();
        var worker1 = workerPool.StartWorker();

        var reshardingTable = new ReshardingTable(2);
        var coordinator = new GameMigrationCoordinator(reshardingTable, workerPool);

        workerPool.TryPost(worker0, new InboundMessage(0, "game-scale", "token", ServerCommandNames.CreateItem,
            """{"itemId":"ship1","type":"Ship","position":[1,2],"speed":[3,4]}"""));

        ConditionWaiter.WaitUntil(() => workerPool.TryGetGameScope(worker0, "game-scale")?.Contains("ship1") == true);

        workerPool.ScaleDownWorker(worker0, worker1, coordinator);

        var migrated = ConditionWaiter.WaitUntil(() =>
            workerPool.TryGetGameScope(worker0, "game-scale") is null
            && workerPool.TryGetGameScope(worker1, "game-scale")?.Contains("ship1") == true);

        Assert.True(migrated);
        Assert.Equal(1, reshardingTable.ResolveRoute("game-scale"));

        workerPool.StopAll();
    }

    [Fact]
    public void Migration_WhenTargetRejectsAnExistingGame_KeepsSourceRouteAndGame()
    {
        var pool = CreateWorkerPool();
        var source = pool.StartWorker();
        var target = pool.StartWorker();
        var routes = new ReshardingTable(2);
        var coordinator = new GameMigrationCoordinator(routes, pool);

        try
        {
            Assert.True(pool.TryPost(source, CreateItemMessage("game-1", "source-ship", "Ship", [0, 0], [1, 0])));
            Assert.True(pool.TryPost(target, CreateItemMessage("game-1", "target-ship", "Ship", [0, 0], [1, 0])));
            Assert.True(ConditionWaiter.WaitUntil(() => pool.TryGetGameScope(target, "game-1")?.Contains("target-ship") == true));

            coordinator.BeginThreadMigration(new GameMigrationRequest("game-1", source, target));
            Assert.True(pool.TryPost(source, MoveMessage("game-1", "source-ship")));

            Assert.True(ConditionWaiter.WaitUntil(() => pool.TryGetGameScope(source, "game-1") is { } scope
                && scope.Contains("source-ship") && scope.GetItem("source-ship").GetProperty(GameItemProperty.Position) is Vector position
                && position.Equals(new Vector([1, 0]))));
            Assert.Equal(source, routes.ResolveRoute("game-1"));
            Assert.False(pool.TryGetGameScope(target, "game-1")!.Contains("source-ship"));
        }
        finally
        {
            pool.StopAll();
        }
    }

    [Fact]
    public void WorkerPool_AcceptsAndUsesWorkerHostFactory()
    {
        var customFactory = new RecordingWorkerHostFactory();
        var pool = new WorkerPool(
            GameWorkerSettings.CreateDefault(),
            TimeProvider.System,
            NullGameTerminationObserver.Instance,
            new JsonServerCommandDeserializer(),
            new DefaultGameFactory(),
            new JsonServerSnapshotCodec(),
            new RecordingOverflowSink(),
            new InMemorySnapshotStore(),
            customFactory);

        var threadId = pool.StartWorker();

        Assert.Equal(0, threadId);
        Assert.Equal(1, customFactory.CreatedCount);
        Assert.Equal(1, pool.WorkerCount);

        pool.StopAll();
    }

    private sealed class RecordingWorkerHostFactory : IWorkerHostFactory
    {
        public int CreatedCount { get; private set; }
        private readonly DefaultWorkerHostFactory _defaultFactory = new();

        public WorkerCell CreateWorkerCell(
            int threadId,
            GameWorkerSettings settings,
            TimeProvider timeProvider,
            IGameTerminationObserver terminationObserver,
            IServerCommandDeserializer commandDeserializer,
            IGameFactory gameFactory,
            ISnapshotCodec snapshotCodec,
            ITransitResolver transitResolver,
            ITransitOverflowSink overflowSink,
            ISnapshotStore snapshotStore)
        {
            CreatedCount++;
            return _defaultFactory.CreateWorkerCell(
                threadId,
                settings,
                timeProvider,
                terminationObserver,
                commandDeserializer,
                gameFactory,
                snapshotCodec,
                transitResolver,
                overflowSink,
                snapshotStore);
        }
    }

    private WorkerPool CreateWorkerPool()
    {
        return new WorkerPool(
            GameWorkerSettings.CreateDefault(),
            new FixedTimeProvider(TestTimestamp),
            NullGameTerminationObserver.Instance,
            new JsonServerCommandDeserializer(new FixedTimeProvider(TestTimestamp)),
            new DefaultGameFactory(),
            new JsonServerSnapshotCodec(),
            _overflowSink,
            _snapshotStore);
    }
}
