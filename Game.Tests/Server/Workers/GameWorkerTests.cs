namespace Game.Tests.Server.Workers;

using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;
using Game.Tests.Server.Resharding;
using Game = GameServer.Games.Game;

public class GameWorkerTests
{
    [Fact]
    public void ExecuteCycle_ProcessesRemainingMessages_WhenACommandFactoryThrows()
    {
        var settings = GameWorkerSettings.CreateDefault();
        var queue = new BoundedMessageQueue<InboundMessage>(InputQueueCapacity);
        var scheduler = CreateScheduler(settings);
        var deserializer = new JsonServerCommandDeserializer();
        deserializer.RegisterCommandFactory("Fault", (_, _) => throw new ApplicationException("Factory failed."));
        var services = new GameWorkerSupportServices(
            new JsonServerSnapshotCodec(), new FakeTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>>()),
            new RecordingOverflowSink(), new InMemorySnapshotStore());
        var worker = new GameWorker(queue, scheduler, deserializer, new DefaultGameFactory(), settings, services);
        queue.TryWrite(new InboundMessage(0, "fault", "token", "Fault", "{}"));
        queue.TryWrite(CreateItemMessage("valid", "item", "Ship", [1, 2], [3, 4]));

        var cycle = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(1, cycle.RejectedMessageCount);
        Assert.True(scheduler.FindGame("valid")?.Scope.Contains("item"));
    }

    private static readonly DateTimeOffset TestTimestamp = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private const int InputQueueCapacity = 64;

    private readonly RecordingGameTerminationObserver _terminationObserver = new();

    [Fact]
    public void ExecuteCycle_RejectsCorruptMigrationSnapshot_WithoutInterruptingCycle()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(
            0,
            "game-1",
            "system",
            ServerCommandNames.MigrateIn,
            """{"gameId":"game-1","priority":"Normal","items":[{"itemId":"ship1","properties":{"IsAlive":true}}]}"""));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(1, cycleResult.RejectedMessageCount);
        Assert.Null(scheduler.FindGame("game-1"));
    }

    [Fact]
    public void ExecuteCycle_RestoresGame_FromMigrationSnapshot()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(
            0,
            "game-1",
            "system",
            ServerCommandNames.MigrateIn,
            """{"gameId":"game-1","priority":"High","items":[{"itemId":"ship1","properties":{"Type":"Ship","Position":[1,2],"Speed":[0,1]}}]}"""));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        var restoredGame = scheduler.FindGame("game-1");
        Assert.Equal(1, cycleResult.RoutedMessageCount);
        Assert.NotNull(restoredGame);
        Assert.Equal(GamePriority.High, restoredGame.Priority);
        Assert.Equal("Ship", restoredGame.Scope.GetItem("ship1").GetProperty(GameItemProperty.DomainType));
    }

    [Fact]
    public void ExecuteCycle_RoutesCreateItemMessage_AndRunsFullCreationPipeline()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", new[] { 1, 2 }, new[] { 0, 1 }));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        var createdGame = scheduler.FindGame("game-1");
        Assert.Equal(1, cycleResult.RoutedMessageCount);
        Assert.Equal(0, cycleResult.RejectedMessageCount);
        Assert.NotNull(createdGame);
        Assert.Equal("Ship", createdGame!.Scope.GetItem("ship1").GetProperty(GameItemProperty.DomainType));
        Assert.Equal(new Vector(new[] { 1, 2 }), createdGame!.Scope.GetItem("ship1").GetProperty(GameItemProperty.Position));
        Assert.Equal(new Vector(new[] { 0, 1 }), createdGame!.Scope.GetItem("ship1").GetProperty(GameItemProperty.Speed));
    }

    [Fact]
    public void ExecuteCycle_AppliesMoveCommand_AfterItemCreation()
    {
        var (worker, inputQueue, _) = CreateDefaultWorker();
        inputQueue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", new[] { 1, 2 }, new[] { 3, 4 }));
        inputQueue.TryWrite(MoveMessage("game-1", "ship1"));

        worker.ExecuteCycle(TestTimestamp);

        var createdGame = FindCreatedGame("game-1");
        Assert.Equal(new Vector(new[] { 4, 6 }), createdGame!.Scope.GetItem("ship1").GetProperty(GameItemProperty.Position));
    }

    [Fact]
    public void ExecuteCycle_RejectsMessageWithMissingCommandArguments()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Move, """{"wrongField":"x"}"""));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(0, cycleResult.RoutedMessageCount);
        Assert.Equal(1, cycleResult.RejectedMessageCount);
        Assert.Null(scheduler.FindGame("game-1"));
    }

    [Fact]
    public void ExecuteCycle_RejectsMessageWithUnknownCommandName()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", "Teleport", "{}"));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(0, cycleResult.RoutedMessageCount);
        Assert.Equal(1, cycleResult.RejectedMessageCount);
        Assert.Null(scheduler.FindGame("game-1"));
    }

    [Fact]
    public void ExecuteCycle_RejectsMessageWithMalformedJsonArguments()
    {
        var (worker, inputQueue, _) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.CreateItem, "not-a-json"));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(1, cycleResult.RejectedMessageCount);
    }

    [Fact]
    public void ExecuteCycle_RejectsGamesBeyondMaxActiveGamesLimit()
    {
        var settings = new GameWorkerSettings(8, 256, 1, TimeSpan.FromMinutes(5), 100, 100);
        var (worker, inputQueue, scheduler) = CreateWorker(settings);
        inputQueue.TryWrite(MoveMessage("game-1", "ship1"));
        inputQueue.TryWrite(MoveMessage("game-2", "ship1"));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(1, cycleResult.RoutedMessageCount);
        Assert.Equal(1, cycleResult.RejectedMessageCount);
        Assert.Equal(1, cycleResult.FailedCommandCount);
        Assert.Equal(1, scheduler.RegisteredGameCount);
        Assert.NotNull(scheduler.FindGame("game-1"));
        Assert.Null(scheduler.FindGame("game-2"));
    }

    [Fact]
    public void ExecuteCycle_TerminatesSpammingGame_WhenQueueLengthExceedsLimit()
    {
        var settings = new GameWorkerSettings(8, 2, 100, TimeSpan.FromMinutes(5), 100, 100);
        var (worker, inputQueue, scheduler) = CreateWorker(settings);
        Enumerable
            .Range(0, 3)
            .ToList()
            .ForEach(_ => inputQueue.TryWrite(MoveMessage("game-1", "ship1")));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(2, cycleResult.RoutedMessageCount);
        Assert.Equal(1, cycleResult.RejectedMessageCount);
        Assert.Null(scheduler.FindGame("game-1"));
        Assert.Equal(("game-1", GameTerminationReason.FloodQueueOverflow), _terminationObserver.SingleTermination);
    }

    [Fact]
    public void ExecuteCycle_SealsTargetedGame_OnTickMarker_AndRejectsLaterCommandsForIt()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(MoveMessage("game-1", "ship1"));
        inputQueue.TryWrite(MoveMessage("game-1", "ship1"));
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "system", ServerCommandNames.TickMarker, """{"gameId":"game-1"}"""));

        var firstCycle = worker.ExecuteCycle(TestTimestamp);
        inputQueue.TryWrite(MoveMessage("game-1", "ship1"));
        var secondCycle = worker.ExecuteCycle(TestTimestamp.AddSeconds(1));

        Assert.Equal(3, firstCycle.RoutedMessageCount);
        Assert.Equal(0, firstCycle.RejectedMessageCount);
        Assert.Equal(1, firstCycle.DispatchedCommandCount);
        Assert.Equal(2, firstCycle.FailedCommandCount);
        Assert.Equal(1, secondCycle.RejectedMessageCount);
        Assert.Equal(0, secondCycle.DispatchedCommandCount);
        Assert.NotNull(scheduler.FindGame("game-1"));
        Assert.True(FindCreatedGame("game-1")!.CommandQueue.IsSealedByTickMarker);
    }

    [Fact]
    public void ExecuteCycle_SealsWholeWorker_OnGlobalTickMarker_AndSavesFinalSnapshots()
    {
        var (worker, inputQueue, _) = CreateDefaultWorker();
        inputQueue.TryWrite(MoveMessage("game-1", "ship1"));
        inputQueue.TryWrite(new InboundMessage(0, string.Empty, "system", ServerCommandNames.TickMarker, "{}"));
        inputQueue.TryWrite(MoveMessage("game-2", "ship1"));

        var cycleResult = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(2, cycleResult.RoutedMessageCount);
        Assert.Equal(1, cycleResult.RejectedMessageCount);
        Assert.True(worker.IsShutdownCompleted);
    }

    [Fact]
    public void ExecuteCycle_DrainsSealedQueuesBeforeCompletingShutdown()
    {
        var settings = new GameWorkerSettings(
            1, 16, 16, TimeSpan.FromMinutes(5), 16, 64);
        var (worker, queue, _) = CreateWorker(settings);
        queue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", [1, 2], [3, 4]));
        var shutdown = new InboundMessage(0, string.Empty, "system", ServerCommandNames.TickMarker, "{}");
        queue.TryWrite(shutdown);

        worker.ExecuteCycle(TestTimestamp);
        Assert.True(worker.IsSealedByTickMarker);
        Assert.False(worker.IsShutdownCompleted);

        queue.TryWrite(MoveMessage("game-1", "ship1"));
        var finalCycle = worker.ExecuteCycle(TestTimestamp.AddSeconds(1));
        Assert.Equal(1, finalCycle.RejectedMessageCount);
        Assert.True(worker.IsShutdownCompleted);

        queue.TryWrite(shutdown);
        var repeatedShutdown = worker.ExecuteCycle(TestTimestamp.AddSeconds(2));
        Assert.Equal(0, repeatedShutdown.DispatchedCommandCount);
        Assert.True(worker.IsShutdownCompleted);
    }

    [Fact]
    public void ExecuteCycle_DoesNotSavePartialSetOfSnapshots_WhenOneCaptureFails()
    {
        var queue = new BoundedMessageQueue<InboundMessage>(8);
        var settings = GameWorkerSettings.CreateDefault();
        var scheduler = CreateScheduler(settings);
        var snapshots = new InMemorySnapshotStore();
        var codec = new JsonServerSnapshotCodec();
        var router = new SecondaryRouter(scheduler, new JsonServerCommandDeserializer(), new DefaultGameFactory(), settings);
        var services = new GameWorkerSupportServices(codec, new FakeTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>>()),
            new RecordingOverflowSink(), snapshots);
        var worker = new GameWorker(0, queue, router, scheduler, new FailingSecondCapture(), services);
        Assert.True(queue.TryWrite(CreateItemMessage("game-first", "ship1", "Ship", [1, 2], [3, 4])));
        Assert.True(queue.TryWrite(CreateItemMessage("game-second", "ship2", "Ship", [1, 2], [3, 4])));
        worker.ExecuteCycle(TestTimestamp);
        Assert.True(queue.TryWrite(new InboundMessage(0, string.Empty, "system", ServerCommandNames.TickMarker, "{}")));

        Assert.Throws<InvalidOperationException>(() => worker.ExecuteCycle(TestTimestamp));

        Assert.False(worker.IsShutdownCompleted);
        Assert.Empty(snapshots.LoadAll());
        worker.ExecuteCycle(TestTimestamp);
        Assert.True(worker.IsShutdownCompleted);
        Assert.Equal(2, snapshots.SavedSnapshotCount);
    }

    private sealed class FailingSecondCapture : IGameSnapshotService
    {
        private readonly GameSnapshotService _service = new();
        private int _captures;

        public GameSnapshot CaptureSnapshot(Game game)
        {
            if (++_captures == 2)
            {
                throw new InvalidOperationException("Snapshot capture failed.");
            }

            return _service.CaptureSnapshot(game);
        }

        public Game RestoreGame(GameSnapshot snapshot) => _service.RestoreGame(snapshot);
    }

    [Fact]
    public void ExecuteCycle_DrainsGameRestoredDuringShutdown()
    {
        var (worker, queue, scheduler) = CreateDefaultWorker();
        queue.TryWrite(new InboundMessage(
            0, string.Empty, "system", ServerCommandNames.TickMarker, "{}"));
        var snapshot = new JsonServerSnapshotCodec().Serialize(
            new GameSnapshot("game-late", GamePriority.Normal, []));
        queue.TryWrite(new InboundMessage(
            0, "game-late", "system", ServerCommandNames.MigrateIn, snapshot));

        worker.ExecuteCycle(TestTimestamp);

        var restored = Assert.IsType<Game>(scheduler.FindGame("game-late"));
        Assert.True(restored.CommandQueue.IsSealedByTickMarker);
        Assert.True(worker.IsShutdownCompleted);
    }

    [Fact]
    public void ExecuteCycle_RetriesPendingTransfer_WhenDestinationBecomesAvailable()
    {
        var sourceQueue = new BoundedMessageQueue<InboundMessage>(InputQueueCapacity);
        var destinationQueue = new BoundedMessageQueue<InboundMessage>(InputQueueCapacity);
        var writers = new Dictionary<int, IMessageQueueWriter<InboundMessage>> { [0] = sourceQueue };
        var scheduler = CreateScheduler(GameWorkerSettings.CreateDefault());
        var worker = CreateWorkerWithServices(
            sourceQueue, scheduler, new FakeTransitResolver(writers), new RecordingOverflowSink());
        sourceQueue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", [1, 2], [3, 4]));
        worker.ExecuteCycle(TestTimestamp);
        sourceQueue.TryWrite(new InboundMessage(
            0, "game-1", "system", ServerCommandNames.MigrateOut, """{"targetThreadId":1}"""));

        worker.ExecuteCycle(TestTimestamp.AddSeconds(1));
        Assert.NotNull(scheduler.FindGame("game-1"));

        writers.Add(1, destinationQueue);
        worker.ExecuteCycle(TestTimestamp.AddSeconds(2));
        worker.ExecuteCycle(TestTimestamp.AddSeconds(3));

        var transfer = Assert.Single(destinationQueue.DrainAllAvailable());
        Assert.Equal(ServerCommandNames.MigrateIn, transfer.CommandName);
        Assert.NotNull(scheduler.FindGame("game-1"));
    }

    [Fact]
    public void ExecuteCycle_MigratesGameToTargetWorker_AndInstallsProxyForLateMessages()
    {
        var sourceInputQueue = new BoundedMessageQueue<InboundMessage>(InputQueueCapacity);
        var targetInputQueue = new BoundedMessageQueue<InboundMessage>(InputQueueCapacity);
        var sourceScheduler = CreateScheduler(GameWorkerSettings.CreateDefault());
        var targetScheduler = CreateScheduler(GameWorkerSettings.CreateDefault());
        var transitResolver = new FakeTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>>
        {
            [0] = sourceInputQueue,
            [1] = targetInputQueue
        });
        var overflowSink = new RecordingOverflowSink();
        var sourceWorker = CreateWorkerWithServices(sourceInputQueue, sourceScheduler, transitResolver, overflowSink);
        var targetWorker = CreateWorkerWithServices(targetInputQueue, targetScheduler, transitResolver, overflowSink);

        sourceInputQueue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", new[] { 1, 2 }, new[] { 3, 4 }));
        sourceWorker.ExecuteCycle(TestTimestamp);

        sourceInputQueue.TryWrite(new InboundMessage(0, "game-1", "system", ServerCommandNames.MigrateOut, """{"targetThreadId":1}"""));
        sourceWorker.ExecuteCycle(TestTimestamp.AddSeconds(1));

        Assert.NotNull(sourceScheduler.FindGame("game-1"));
        Assert.Equal(1, targetInputQueue.PendingCount);

        targetWorker.ExecuteCycle(TestTimestamp.AddSeconds(1));
        var restoredGame = targetScheduler.FindGame("game-1");

        Assert.NotNull(restoredGame);
        Assert.True(restoredGame.Scope.Contains("ship1"));
        Assert.Equal(new Vector(new[] { 1, 2 }), restoredGame.Scope.GetItem("ship1").GetProperty(GameItemProperty.Position));

        sourceInputQueue.TryWrite(MoveMessage("game-1", "ship1"));
        sourceWorker.ExecuteCycle(TestTimestamp.AddSeconds(2));
        Assert.Null(sourceScheduler.FindGame("game-1"));
        targetWorker.ExecuteCycle(TestTimestamp.AddSeconds(2));

        Assert.Equal(
            new Vector(new[] { 4, 6 }),
            targetScheduler.FindGame("game-1")!.Scope.GetItem("ship1").GetProperty(GameItemProperty.Position));
    }

    [Fact]
    public void ExecuteCycle_SuspendsGame_OnSuspendCommand_AndResumesOnResumeMessage()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(MoveMessage("game-1", "ship1"));
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Suspend, "{}"));
        worker.ExecuteCycle(TestTimestamp);

        var suspendedGame = FindCreatedGame("game-1");
        Assert.NotNull(suspendedGame);
        Assert.True(suspendedGame.IsAwaitingExternalEvent);

        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Resume, "{}"));
        worker.ExecuteCycle(TestTimestamp.AddSeconds(1));

        var resumedGame = FindCreatedGame("game-1");
        Assert.NotNull(resumedGame);
        Assert.False(resumedGame.IsAwaitingExternalEvent);
    }

    [Fact]
    public void ExecuteCycle_TerminatesGame_AwaitingLongerThanWatchdogThreshold()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Suspend, "{}"));
        worker.ExecuteCycle(TestTimestamp);

        var cycleResult = worker.ExecuteCycle(TestTimestamp.AddMinutes(6));

        Assert.Equal(new[] { "game-1" }, cycleResult.TerminatedGameIds);
        Assert.Null(scheduler.FindGame("game-1"));
        Assert.Equal(("game-1", GameTerminationReason.WatchdogAwaitTimeout), _terminationObserver.SingleTermination);
    }

    [Fact]
    public void ExecuteCycle_ProcessesResumeAfterPendingSuspend()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Suspend, "{}"));
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Resume, "{}"));
        inputQueue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", [0, 0], [1, 0]));

        worker.ExecuteCycle(TestTimestamp);

        var game = scheduler.FindGame("game-1")!;
        Assert.False(game.IsAwaitingExternalEvent);
        Assert.True(game.Scope.Contains("ship1"));
    }

    [Fact]
    public void Snapshot_PreservesResumeForPendingSuspend()
    {
        var settings = new GameWorkerSettings(1, 256, 100, TimeSpan.FromMinutes(5), 100, 100);
        var (worker, inputQueue, scheduler) = CreateWorker(settings);
        inputQueue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", [0, 0], [1, 0]));
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Suspend, "{}"));
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Resume, "{}"));
        worker.ExecuteCycle(TestTimestamp);

        var service = new GameSnapshotService();
        var restored = service.RestoreGame(service.CaptureSnapshot(scheduler.FindGame("game-1")!));
        restored.ExecuteBatch(1);

        Assert.False(restored.IsAwaitingExternalEvent);
    }

    [Fact]
    public void ExecuteCycle_RemovesExpiredGameFromRoutingBeforeRecreatingIt()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();
        inputQueue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.Suspend, "{}"));
        worker.ExecuteCycle(TestTimestamp);
        worker.ExecuteCycle(TestTimestamp.AddMinutes(6));

        inputQueue.TryWrite(CreateItemMessage("game-1", "ship1", "Ship", [0, 0], [1, 0]));
        worker.ExecuteCycle(TestTimestamp.AddMinutes(6));

        Assert.True(scheduler.FindGame("game-1")!.Scope.Contains("ship1"));
    }

    private Game? FindCreatedGame(string gameId)
    {
        return _terminationObserver.SchedulerRef.FindGame(gameId);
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
    public void GameWorker_AllowsDynamicRegistrationOfControlHandlers_AndResolvesFromIoC()
    {
        using var testScope = IoCTestScope.Initialize();

        var inputQueue = new BoundedMessageQueue<InboundMessage>(10);
        var settings = GameWorkerSettings.CreateDefault();
        var scheduler = new PriorityRoundRobinScheduler(
            settings,
            new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond),
            new NullGameTerminationObserver());

        var supportServices = new GameWorkerSupportServices(
            new JsonServerSnapshotCodec(),
            new FakeTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>>()),
            new RecordingOverflowSink(),
            new InMemorySnapshotStore());

        var worker = new GameWorker(
            inputQueue,
            scheduler,
            new JsonServerCommandDeserializer(new FixedTimeProvider(TestTimestamp)),
            new DefaultGameFactory(),
            settings,
            supportServices);

        bool customHandlerCalled = false;
        worker.RegisterControlHandler("Server.CustomPing", msg =>
        {
            customHandlerCalled = true;
            return true;
        });

        inputQueue.TryWrite(new InboundMessage(0, "game-1", "tok", "Server.CustomPing", "{}"));
        var result = worker.ExecuteCycle(TestTimestamp);

        Assert.True(customHandlerCalled);
        Assert.Equal(1, result.RoutedMessageCount);

        bool iocHandlerCalled = false;
        Ioc.Resolve<ICommand>("IoC.Register", "Server.ControlHandler.Server.Inspect", (Func<object[], object>)(args =>
        {
            return new Func<InboundMessage, bool>(msg =>
            {
                iocHandlerCalled = true;
                return true;
            });
        })).Execute();

        inputQueue.TryWrite(new InboundMessage(0, "game-1", "tok", "Server.Inspect", "{}"));
        var iocResult = worker.ExecuteCycle(TestTimestamp);

        Assert.True(iocHandlerCalled);
        Assert.Equal(1, iocResult.RoutedMessageCount);
    }

    [Fact]
    public void GameWorker_RejectsUnreservedControlHandlerNames()
    {
        var (worker, _, _) = CreateDefaultWorker();

        Assert.Throws<ArgumentException>(() => worker.RegisterControlHandler("Move", _ => true));
    }

    [Fact]
    public void WorkerCycle_DoesNotCrash_WhenCommandArgumentsAreNotJsonObject()
    {
        var (worker, inputQueue, scheduler) = CreateDefaultWorker();

        inputQueue.TryWrite(new InboundMessage(0, "game-invalid", "token", ServerCommandNames.CreateItem, "12345"));
        inputQueue.TryWrite(new InboundMessage(0, "game-valid", "token", ServerCommandNames.CreateItem,
            """{"itemId":"item1","type":"Ship","position":[1,2],"speed":[3,4]}"""));

        var result = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(1, result.RejectedMessageCount);
        Assert.Equal(1, result.RoutedMessageCount);
        Assert.NotNull(scheduler.FindGame("game-valid"));
        Assert.True(scheduler.FindGame("game-valid")!.Scope.Contains("item1"));
    }

    [Fact]
    public void WorkerCycle_DoesNotCrash_WhenControlMessageHasCorruptedPayload()
    {
        var (worker, inputQueue, _) = CreateDefaultWorker();

        inputQueue.TryWrite(new InboundMessage(0, "game-mig", "system", ServerCommandNames.MigrateOut, "INVALID_NOT_JSON"));
        inputQueue.TryWrite(new InboundMessage(0, "game-tick", "system", ServerCommandNames.TickMarker, "{corrupted:"));

        var result = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(2, result.RejectedMessageCount);
    }

    [Fact]
    public void GameWorker_HasReadyWork_ReflectsSchedulerReadyCommands()
    {
        var (worker, _, scheduler) = CreateDefaultWorker();

        Assert.False(worker.HasReadyWork);

        var game = new Game("game-1", GamePriority.Normal, new Scope());
        game.CommandQueue.Enqueue(new RecordingCommand());
        scheduler.Register(game);

        Assert.True(worker.HasReadyWork);

        worker.ExecuteCycle(TestTimestamp);

        Assert.False(worker.HasReadyWork);
    }

    [Fact]
    public void GameWorker_RouteAndDispatch_TalliesCountsInSinglePass()
    {
        var (worker, inputQueue, _) = CreateDefaultWorker();

        inputQueue.TryWrite(new InboundMessage(0, "missing", "tok", ServerCommandNames.Resume, "{}"));
        inputQueue.TryWrite(new InboundMessage(0, "g", "tok", "UnknownCommand", "{}"));

        var result = worker.ExecuteCycle(TestTimestamp);

        Assert.Equal(0, result.RoutedMessageCount);
        Assert.Equal(2, result.RejectedMessageCount);
    }

    private (GameWorker Worker, BoundedMessageQueue<InboundMessage> InputQueue, PriorityRoundRobinScheduler Scheduler) CreateDefaultWorker()
    {
        return CreateWorker(GameWorkerSettings.CreateDefault());
    }

    private PriorityRoundRobinScheduler CreateScheduler(GameWorkerSettings settings)
    {
        return new PriorityRoundRobinScheduler(
            settings,
            new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond),
            _terminationObserver);
    }

    private GameWorker CreateWorkerWithServices(
        BoundedMessageQueue<InboundMessage> inputQueue,
        PriorityRoundRobinScheduler scheduler,
        FakeTransitResolver transitResolver,
        RecordingOverflowSink overflowSink)
    {
        var supportServices = new GameWorkerSupportServices(
            new JsonServerSnapshotCodec(),
            transitResolver,
            overflowSink,
            new InMemorySnapshotStore());

        return new GameWorker(
            inputQueue,
            scheduler,
            new JsonServerCommandDeserializer(new FixedTimeProvider(TestTimestamp)),
            new DefaultGameFactory(),
            GameWorkerSettings.CreateDefault(),
            supportServices);
    }

    private (GameWorker Worker, BoundedMessageQueue<InboundMessage> InputQueue, PriorityRoundRobinScheduler Scheduler) CreateWorker(GameWorkerSettings settings)
    {
        var inputQueue = new BoundedMessageQueue<InboundMessage>(InputQueueCapacity);
        var scheduler = new PriorityRoundRobinScheduler(
            settings,
            new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond),
            _terminationObserver);
        var transitResolver = new FakeTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>> { [0] = inputQueue });
        var supportServices = new GameWorkerSupportServices(
            new JsonServerSnapshotCodec(),
            transitResolver,
            new RecordingOverflowSink(),
            new InMemorySnapshotStore());
        var worker = new GameWorker(
            inputQueue,
            scheduler,
            new JsonServerCommandDeserializer(new FixedTimeProvider(TestTimestamp)),
            new DefaultGameFactory(),
            settings,
            supportServices);

        _terminationObserver.SchedulerRef = scheduler;

        return (worker, inputQueue, scheduler);
    }

    private sealed class RecordingGameTerminationObserver : IGameTerminationObserver
    {
        public PriorityRoundRobinScheduler SchedulerRef { get; set; } = null!;

        public List<(string GameId, GameTerminationReason Reason)> Terminations { get; } = [];

        public (string GameId, GameTerminationReason Reason)? SingleTermination =>
            Terminations.Count == 1 ? Terminations[0] : null;

        public void NotifyGameTerminated(string gameId, GameTerminationReason terminationReason)
        {
            Terminations.Add((gameId, terminationReason));
        }
    }
}
