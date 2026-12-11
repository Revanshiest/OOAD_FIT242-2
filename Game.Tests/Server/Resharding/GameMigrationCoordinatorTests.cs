using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;

namespace Game.Tests.Server.Resharding;

public class GameMigrationCoordinatorTests
{
    [Fact]
    public void BeginThreadMigration_DoesNotPost_WhenTargetIsInvalid()
    {
        var routes = new ReshardingTable(1);
        var messages = new List<(int ThreadId, InboundMessage Message)>();
        var coordinator = new GameMigrationCoordinator(routes, new RecordingMessagePoster(messages));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            coordinator.BeginThreadMigration(new GameMigrationRequest("game-1", 0, 2)));
        Assert.Empty(messages);
    }

    [Fact]
    public void Migration_WhenTargetIsMissing_PreservesSourceGame()
    {
        var now = DateTimeOffset.UtcNow;
        var queue = new BoundedMessageQueue<InboundMessage>(16);
        var settings = GameWorkerSettings.CreateDefault();
        var scheduler = new PriorityRoundRobinScheduler(settings, new CommandRateLimiter(16, 64), new NullGameTerminationObserver());
        var services = new GameWorkerSupportServices(new JsonServerSnapshotCodec(),
            new TestTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>>()),
            new RecordingOverflowSink(), new InMemorySnapshotStore());
        var worker = new GameWorker(queue, scheduler, new JsonServerCommandDeserializer(TimeProvider.System),
            new DefaultGameFactory(), settings, services);
        queue.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.CreateItem,
            """{"itemId":"ship1","type":"Ship","position":[1,2],"speed":[3,4]}"""));
        worker.ExecuteCycle(now);
        queue.TryWrite(new InboundMessage(0, "game-1", "system", ServerCommandNames.MigrateOut,
            """{"targetThreadId":1}"""));

        worker.ExecuteCycle(now.AddSeconds(1));

        Assert.True(scheduler.FindGame("game-1")?.Scope.Contains("ship1"));
    }

    [Fact]
    public void BeginThreadMigration_KeepsSourceRoute_AndPostsMigrateOutToSourceWorker()
    {
        var reshardingTable = new ReshardingTable(2);
        var postedMessages = new List<(int ThreadId, InboundMessage Message)>();
        var messagePoster = new RecordingMessagePoster(postedMessages);
        var migrationCoordinator = new GameMigrationCoordinator(reshardingTable, messagePoster);
        reshardingTable.SetRoute("game-1", 0);

        migrationCoordinator.BeginThreadMigration(new GameMigrationRequest("game-1", 0, 1));

        Assert.Equal(0, reshardingTable.ResolveRoute("game-1"));
        var (postedThreadId, postedMessage) = Assert.Single(postedMessages);
        Assert.Equal(0, postedThreadId);
        Assert.Equal("game-1", postedMessage.GameId);
        Assert.Equal(ServerCommandNames.MigrateOut, postedMessage.CommandName);
        Assert.Contains("\"targetThreadId\":1", postedMessage.CommandArguments);
    }

    [Fact]
    public void BeginThreadMigration_ThrowsInvalidOperationException_WhenSourceWorkerRejectsPosting()
    {
        var routes = new ReshardingTable(2);
        routes.SetRoute("game-1", 0);
        var migrationCoordinator = new GameMigrationCoordinator(routes, new RejectingMessagePoster());

        Assert.Throws<InvalidOperationException>(() =>
            migrationCoordinator.BeginThreadMigration(new GameMigrationRequest("game-1", 0, 1)));
        Assert.Equal(0, routes.ResolveRoute("game-1"));
    }

    [Fact]
    public void Migration_RetriesRejectedSnapshot_AndDeliversBufferedCommandsThroughAFullTargetQueue()
    {
        var now = DateTimeOffset.UnixEpoch;
        var sourceInput = new BoundedMessageQueue<InboundMessage>(16);
        var targetInput = new BoundedMessageQueue<InboundMessage>(1);
        var transit = new TestTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>> { [1] = targetInput });
        var snapshotStore = new InMemorySnapshotStore();
        var sourceServices = new GameWorkerSupportServices(
            new JsonServerSnapshotCodec(), transit, new RecordingOverflowSink(), snapshotStore);
        var targetServices = sourceServices with { SnapshotCodec = new RejectFirstSnapshotCodec() };
        var settings = GameWorkerSettings.CreateDefault();
        var sourceScheduler = new PriorityRoundRobinScheduler(settings, new PermissiveRateLimiter(), new NullGameTerminationObserver());
        var targetScheduler = new PriorityRoundRobinScheduler(settings, new PermissiveRateLimiter(), new NullGameTerminationObserver());
        var source = new GameWorker(sourceInput, sourceScheduler, new JsonServerCommandDeserializer(), new DefaultGameFactory(), settings, sourceServices);
        var target = new GameWorker(targetInput, targetScheduler, new JsonServerCommandDeserializer(), new DefaultGameFactory(), settings, targetServices);

        Assert.True(sourceInput.TryWrite(new InboundMessage(0, "game-1", "token", ServerCommandNames.CreateItem,
            """{"itemId":"ship1","type":"Ship","position":[1,2],"speed":[3,4]}""")));
        source.ExecuteCycle(now);

        Assert.True(sourceInput.TryWrite(new InboundMessage(0, "game-1", "system", ServerCommandNames.MigrateOut,
            """{"targetThreadId":1}""")));
        var move = new InboundMessage(0, "game-1", "token", ServerCommandNames.Move, """{"itemId":"ship1"}""");
        Assert.True(sourceInput.TryWrite(move));
        Assert.True(sourceInput.TryWrite(move));
        Assert.Equal(0, source.ExecuteCycle(now).RejectedMessageCount);
        Assert.Equal(1, target.ExecuteCycle(now).RejectedMessageCount);
        Assert.NotNull(sourceScheduler.FindGame("game-1"));
        Assert.Null(targetScheduler.FindGame("game-1"));

        source.ExecuteCycle(now);
        Assert.Equal(0, target.ExecuteCycle(now).RejectedMessageCount);
        Assert.NotNull(sourceScheduler.FindGame("game-1"));
        Assert.True(targetInput.TryWrite(new InboundMessage(1, string.Empty, "system", ServerCommandNames.TickMarker, "{}")));
        target.ExecuteCycle(now);
        Assert.True(target.IsShutdownCompleted);

        source.ExecuteCycle(now);
        Assert.NotNull(sourceScheduler.FindGame("game-1"));
        Assert.Equal(0, target.ExecuteCycle(now).RejectedMessageCount);
        source.ExecuteCycle(now);
        Assert.Null(sourceScheduler.FindGame("game-1"));
        Assert.Equal(0, target.ExecuteCycle(now).RejectedMessageCount);

        var restored = Assert.Single(snapshotStore.LoadAll());
        var item = new GameSnapshotService().RestoreGame(restored).Scope.GetItem("ship1");
        Assert.Equal(new Vector([7, 10]), item.GetProperty("Position"));
    }

    private sealed class RejectFirstSnapshotCodec : ISnapshotCodec
    {
        private readonly JsonServerSnapshotCodec _codec = new();
        private int _attempts;

        public string Serialize(GameSnapshot snapshot) => _codec.Serialize(snapshot);

        public GameSnapshot Deserialize(string payload)
        {
            if (++_attempts == 1)
            {
                throw new ArgumentException("Snapshot rejected on first delivery.");
            }

            return _codec.Deserialize(payload);
        }
    }

    [Fact]
    public void Migration_WhenClientMessageArrivesAtTargetBeforeMigrateIn_SnapshotIsMergedAndNotDiscarded()
    {
        var testTimestamp = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var targetInputQueue = new BoundedMessageQueue<InboundMessage>(16);
        var overflowSink = new RecordingOverflowSink();
        var supportServices = new GameWorkerSupportServices(
            new JsonServerSnapshotCodec(),
            new TestTransitResolver(new Dictionary<int, IMessageQueueWriter<InboundMessage>>()),
            overflowSink,
            new InMemorySnapshotStore());

        var scheduler = new PriorityRoundRobinScheduler(
            GameWorkerSettings.CreateDefault(),
            new CommandRateLimiter(16, 64),
            new NullGameTerminationObserver());

        var targetWorker = new GameWorker(
            targetInputQueue,
            scheduler,
            new JsonServerCommandDeserializer(new FixedTimeProvider(testTimestamp)),
            new DefaultGameFactory(),
            GameWorkerSettings.CreateDefault(),
            supportServices);

        targetInputQueue.TryWrite(new InboundMessage(1, "game-1", "token", ServerCommandNames.Move,
            """{"itemId":"ship1"}"""));
        targetWorker.ExecuteCycle(testTimestamp);

        var initialGame = scheduler.FindGame("game-1");
        Assert.NotNull(initialGame);
        Assert.False(initialGame.Scope.Contains("ship1"));

        const string snapshotJson = """
        {
            "gameId": "game-1",
            "priority": "Normal",
            "items": [
                {
                    "itemId": "ship1",
                    "properties": {"Type":"Ship","Position":[10,20],"Speed":[1,2]}
                }
            ]
        }
        """;
        targetInputQueue.TryWrite(new InboundMessage(1, "game-1", "system", ServerCommandNames.MigrateIn, snapshotJson));
        var cycleResult = targetWorker.ExecuteCycle(testTimestamp.AddSeconds(1));

        Assert.Equal(0, cycleResult.RejectedMessageCount);
        var gameAfterMigration = scheduler.FindGame("game-1");
        Assert.NotNull(gameAfterMigration);
        Assert.True(gameAfterMigration.Scope.Contains("ship1"));
        var item = gameAfterMigration.Scope.GetItem("ship1");
        Assert.Equal(new Vector([10, 20]), item.GetProperty("Position"));
    }

    [Fact]
    public void GameMigrationCoordinator_ImplementsIGameMigrationCoordinator_Abstraction()
    {
        var reshardingTable = new ReshardingTable(2);
        var migrationPoster = new RecordingMessagePoster([]);
        var migrationCoord = new GameMigrationCoordinator(reshardingTable, migrationPoster);
        Assert.IsAssignableFrom<IGameMigrationCoordinator>(migrationCoord);
    }

    private sealed class TestTransitResolver(IReadOnlyDictionary<int, IMessageQueueWriter<InboundMessage>> writers) : ITransitResolver
    {
        public IMessageQueueWriter<InboundMessage> ResolveWriter(int threadId)
        {
            if (writers.TryGetValue(threadId, out var writer))
            {
                return writer;
            }

            throw new KeyNotFoundException($"Worker '{threadId}' not found.");
        }
    }

    private sealed class RecordingMessagePoster(List<(int ThreadId, InboundMessage Message)> postedMessages) : IWorkerMessagePoster
    {
        public bool TryPost(int threadId, InboundMessage message)
        {
            postedMessages.Add((threadId, message));
            return true;
        }
    }

    private sealed class RejectingMessagePoster : IWorkerMessagePoster
    {
        public bool TryPost(int threadId, InboundMessage message)
        {
            return false;
        }
    }
}
