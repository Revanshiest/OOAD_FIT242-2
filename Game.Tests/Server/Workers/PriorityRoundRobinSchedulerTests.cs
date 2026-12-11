namespace Game.Tests.Server.Workers;

using GameServer.Games;
using GameServer.Messaging;
using GameServer.Workers;
using Game = GameServer.Games.Game;

public class PriorityRoundRobinSchedulerTests
{
    [Fact]
    public void ScheduleCycle_ExecutesOtherReadyGames_WhenFailureObserverThrows()
    {
        var scheduler = new PriorityRoundRobinScheduler(
            GameWorkerSettings.CreateDefault(), new CommandRateLimiter(16, 64), new NullGameTerminationObserver());
        var first = new Game("first", GamePriority.Normal, new Scope());
        var second = new Game("second", GamePriority.Normal, new Scope());
        first.Tell(new ActionCommand(() => throw new InvalidOperationException("Command failed.")));
        var command = new RecordingCommand();
        second.Tell(command);
        scheduler.Register(first);
        scheduler.Register(second);
        scheduler.CommandExecutionFailed += (_, _) => throw new ApplicationException("Observer failed.");

        var result = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(1, result.FailedCommandCount);
        Assert.True(command.WasExecuted);
    }

    private static readonly DateTimeOffset TestTimestamp = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private const int CommandQuantum = 4;

    private readonly List<string> _executionLog = [];
    private readonly RecordingGameTerminationObserver _terminationObserver = new();

    [Fact]
    public void Register_And_FindGame_ReturnRegisteredGame()
    {
        var scheduler = CreateScheduler();
        var game = CreateGame("game-1");

        scheduler.Register(game);

        Assert.Same(game, scheduler.FindGame("game-1"));
        Assert.Equal(1, scheduler.RegisteredGameCount);
    }

    [Fact]
    public void Scheduler_SetsGameIoCScope_DuringCommandExecution()
    {
        using var testScope = IoCTestScope.Initialize();
        var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");

        var gameScope = new Scope();
        Assert.NotNull(gameScope.IocScope);

        Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", gameScope.IocScope).Execute();
        Ioc.Resolve<ICommand>("IoC.Register", "GamePrivateValue", (object[] _) => "PrivateSecret42").Execute();

        Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", rootScope).Execute();

        Assert.ThrowsAny<Exception>(() => Ioc.Resolve<string>("GamePrivateValue"));

        string? resolvedValueInsideExecution = null;
        var testCommand = new ActionCommand(() =>
        {
            resolvedValueInsideExecution = Ioc.Resolve<string>("GamePrivateValue");
        });

        var game = new Game("game-scope-test", GamePriority.High, gameScope);
        game.Tell(testCommand);

        var scheduler = new PriorityRoundRobinScheduler(
            GameWorkerSettings.CreateDefault(),
            new CommandRateLimiter(16, 64),
            new NullGameTerminationObserver());

        scheduler.Register(game);

        var outcome = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(1, outcome.DispatchedCommandCount);
        Assert.Equal(0, outcome.FailedCommandCount);
        Assert.Equal("PrivateSecret42", resolvedValueInsideExecution);

        Assert.ThrowsAny<Exception>(() => Ioc.Resolve<string>("GamePrivateValue"));
    }

    [Fact]
    public void PriorityRoundRobinScheduler_AcceptsIGameRateLimiter_Abstraction()
    {
        var mockLimiter = new MockRateLimiter();
        var scheduler = new PriorityRoundRobinScheduler(
            GameWorkerSettings.CreateDefault(),
            mockLimiter,
            new NullGameTerminationObserver());

        var game = new Game("g-lim", GamePriority.Normal, new Scope());
        game.CommandQueue.Enqueue(new ActionCommand(() => { }));
        scheduler.Register(game);

        scheduler.ScheduleCycle(TestTimestamp);

        Assert.True(mockLimiter.TryAdmitCalled);
    }

    [Fact]
    public void Scheduler_InterleavesHighAndNormalPriorityGames_PreventingStarvation()
    {
        var settings = new GameWorkerSettings(1, 256, 100, TimeSpan.FromMinutes(5), 100, 100);
        var scheduler = new PriorityRoundRobinScheduler(
            settings,
            new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond),
            new NullGameTerminationObserver());

        var executionOrder = new List<string>();

        foreach (var i in Enumerable.Range(1, 6))
        {
            var highGame = new Game($"high-{i}", GamePriority.High, new Scope());
            highGame.CommandQueue.Enqueue(new LogCommand($"high-{i}", executionOrder));
            scheduler.Register(highGame);
        }

        foreach (var i in Enumerable.Range(1, 2))
        {
            var normalGame = new Game($"normal-{i}", GamePriority.Normal, new Scope());
            normalGame.CommandQueue.Enqueue(new LogCommand($"normal-{i}", executionOrder));
            scheduler.Register(normalGame);
        }

        scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(8, executionOrder.Count);
        Assert.Equal("high-1", executionOrder[0]);
        Assert.Equal("high-2", executionOrder[1]);
        Assert.Equal("high-3", executionOrder[2]);
        Assert.Equal("normal-1", executionOrder[3]);
        Assert.Equal("high-4", executionOrder[4]);
        Assert.Equal("high-5", executionOrder[5]);
        Assert.Equal("high-6", executionOrder[6]);
        Assert.Equal("normal-2", executionOrder[7]);
    }

    [Fact]
    public void Scheduler_TracksAndNotifiesExceptions_ViaEvent()
    {
        var settings = GameWorkerSettings.CreateDefault();
        var scheduler = new PriorityRoundRobinScheduler(
            settings,
            new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond),
            new NullGameTerminationObserver());

        Exception? capturedException = null;
        ICommand? capturedCommand = null;
        scheduler.CommandExecutionFailed += (cmd, ex) =>
        {
            capturedCommand = cmd;
            capturedException = ex;
        };

        var failingCommand = new FailingCommand();
        var game = new Game("game-err", GamePriority.Normal, new Scope());
        game.CommandQueue.Enqueue(failingCommand);
        scheduler.Register(game);

        var outcome = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(1, outcome.FailedCommandCount);
        Assert.Same(failingCommand, capturedCommand);
        Assert.NotNull(capturedException);
        Assert.IsType<InvalidOperationException>(capturedException);
    }

    private sealed class ActionCommand(Action action) : ICommand
    {
        public void Execute() => action();
    }

    private sealed class FailingCommand : ICommand
    {
        public void Execute() => throw new InvalidOperationException("Command execution failed intentionally.");
    }

    private sealed class MockRateLimiter : IGameRateLimiter
    {
        public bool TryAdmitCalled { get; private set; }

        public bool TryAdmit(string gameId, DateTimeOffset currentTime)
        {
            TryAdmitCalled = true;
            return true;
        }
    }

    [Fact]
    public void Register_ThrowsInvalidOperationException_WhenGameAlreadyRegistered()
    {
        var scheduler = CreateScheduler();
        scheduler.Register(CreateGame("game-1"));

        Assert.Throws<InvalidOperationException>(() => scheduler.Register(CreateGame("game-1")));
    }

    [Fact]
    public void ScheduleCycle_ExecutesAtMostQuantumCommandsPerGamePerCycle()
    {
        var scheduler = CreateScheduler();
        var game = CreateGame("game-1");
        QueueCommands(game, 10);
        scheduler.Register(game);

        var firstCycle = scheduler.ScheduleCycle(TestTimestamp);
        var secondCycle = scheduler.ScheduleCycle(TestTimestamp);
        var thirdCycle = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(CommandQuantum, firstCycle.DispatchedCommandCount);
        Assert.Equal(CommandQuantum, secondCycle.DispatchedCommandCount);
        Assert.Equal(10 - CommandQuantum * 2, thirdCycle.DispatchedCommandCount);
        Assert.Empty(firstCycle.TerminatedGameIds);
    }

    [Fact]
    public void ScheduleCycle_DoesNotDispatch_GamesWithoutQueuedCommands()
    {
        var scheduler = CreateScheduler();
        scheduler.Register(CreateGame("game-1"));

        var scheduleOutcome = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(0, scheduleOutcome.DispatchedCommandCount);
    }

    [Fact]
    public void ScheduleCycle_ServesHighPriorityGamesBeforeNormalPriorityGames()
    {
        var scheduler = CreateScheduler();
        var normalGame = CreateGame("game-normal", GamePriority.Normal);
        var highGame = CreateGame("game-high", GamePriority.High);
        normalGame.CommandQueue.Enqueue(new LogCommand("normal", _executionLog));
        highGame.CommandQueue.Enqueue(new LogCommand("high", _executionLog));
        scheduler.Register(normalGame);
        scheduler.Register(highGame);

        scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(new[] { "high", "normal" }, _executionLog);
    }

    [Fact]
    public void ScheduleCycle_KeepsServingNormalPriorityGames_EveryCycleWithoutStarvation()
    {
        var scheduler = CreateScheduler();
        var highGame = CreateGame("game-high", GamePriority.High);
        var normalGame = CreateGame("game-normal", GamePriority.Normal);
        QueueCommands(highGame, CommandQuantum * 3);
        QueueCommands(normalGame, CommandQuantum * 3);
        scheduler.Register(highGame);
        scheduler.Register(normalGame);

        var firstCycle = scheduler.ScheduleCycle(TestTimestamp);
        var secondCycle = scheduler.ScheduleCycle(TestTimestamp);
        var thirdCycle = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(CommandQuantum * 2, firstCycle.DispatchedCommandCount);
        Assert.Equal(CommandQuantum * 2, secondCycle.DispatchedCommandCount);
        Assert.Equal(CommandQuantum * 2, thirdCycle.DispatchedCommandCount);
        Assert.Equal(0, scheduler.FindGame("game-normal")!.CommandQueue.Count);
        Assert.Equal(0, scheduler.FindGame("game-high")!.CommandQueue.Count);
    }

    [Fact]
    public void NotifyCommandsQueued_ExcludesAwaitingGame_FromReadyRotation()
    {
        var scheduler = CreateScheduler();
        var game = CreateGame("game-1");
        game.SuspendForExternalEvent(TestTimestamp);
        scheduler.Register(game);
        game.CommandQueue.Enqueue(new LogCommand("suspended", _executionLog));

        scheduler.NotifyCommandsQueued(game);
        var scheduleOutcome = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(0, scheduleOutcome.DispatchedCommandCount);
        Assert.Empty(_executionLog);
    }

    [Fact]
    public void ScheduleCycle_ResumesDispatch_AfterGameResumesFromAwaiting()
    {
        var scheduler = CreateScheduler();
        var game = CreateGame("game-1");
        game.SuspendForExternalEvent(TestTimestamp);
        scheduler.Register(game);
        game.CommandQueue.Enqueue(new LogCommand("resumed", _executionLog));

        game.ResumeFromExternalEvent();
        scheduler.NotifyCommandsQueued(game);
        var scheduleOutcome = scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(1, scheduleOutcome.DispatchedCommandCount);
        Assert.Equal(new[] { "resumed" }, _executionLog);
    }

    [Fact]
    public void ScheduleCycle_KeepsAwaitingGame_WhenAwaitDurationReachesThresholdExactly()
    {
        var scheduler = CreateSchedulerWithAwaitThreshold(TimeSpan.FromMinutes(5));
        var game = CreateGame("game-1");
        game.SuspendForExternalEvent(TestTimestamp);
        scheduler.Register(game);

        scheduler.ScheduleCycle(TestTimestamp.AddMinutes(5));

        Assert.NotNull(scheduler.FindGame("game-1"));
    }

    [Fact]
    public void ScheduleCycle_TerminatesAwaitingGame_AfterAwaitThresholdIsExceeded()
    {
        var scheduler = CreateSchedulerWithAwaitThreshold(TimeSpan.FromMinutes(5));
        var game = CreateGame("game-1");
        game.SuspendForExternalEvent(TestTimestamp);
        scheduler.Register(game);

        var scheduleOutcome = scheduler.ScheduleCycle(TestTimestamp.AddMinutes(5).AddMilliseconds(1));

        Assert.Equal(new[] { "game-1" }, scheduleOutcome.TerminatedGameIds);
        Assert.Null(scheduler.FindGame("game-1"));
        Assert.Equal(("game-1", GameTerminationReason.WatchdogAwaitTimeout), _terminationObserver.SingleTermination);
    }

    [Fact]
    public void ScheduleCycle_TerminatesOnlyExpiredAwaitingGames()
    {
        var scheduler = CreateSchedulerWithAwaitThreshold(TimeSpan.FromMinutes(5));
        var expiredGame = CreateGame("game-expired");
        var freshGame = CreateGame("game-fresh");
        expiredGame.SuspendForExternalEvent(TestTimestamp);
        freshGame.SuspendForExternalEvent(TestTimestamp.AddMinutes(4));
        scheduler.Register(expiredGame);
        scheduler.Register(freshGame);

        var scheduleOutcome = scheduler.ScheduleCycle(TestTimestamp.AddMinutes(6));

        Assert.Equal(new[] { "game-expired" }, scheduleOutcome.TerminatedGameIds);
        Assert.NotNull(scheduler.FindGame("game-fresh"));
    }

    [Fact]
    public void Unregister_RemovesGame_AndNotifiesObserverWithProvidedReason()
    {
        var scheduler = CreateScheduler();
        scheduler.Register(CreateGame("game-1"));

        scheduler.Unregister("game-1", GameTerminationReason.FloodQueueOverflow);

        Assert.Null(scheduler.FindGame("game-1"));
        Assert.Equal(0, scheduler.RegisteredGameCount);
        Assert.Equal(("game-1", GameTerminationReason.FloodQueueOverflow), _terminationObserver.SingleTermination);
    }

    [Fact]
    public void Unregister_ThrowsKeyNotFoundException_WhenGameIsNotRegistered()
    {
        var scheduler = CreateScheduler();

        Assert.Throws<KeyNotFoundException>(() =>
            scheduler.Unregister("missing", GameTerminationReason.FloodQueueOverflow));
    }

    [Fact]
    public void ScheduleCycle_StopsAtSuspensionAndPreservesRemainingCommands()
    {
        var scheduler = CreateScheduler();
        var game = CreateGame("game-1");
        game.CommandQueue.Enqueue(new SuspendGameCommand(game, new FixedTimeProvider(TestTimestamp)));
        game.CommandQueue.Enqueue(new LogCommand("after", _executionLog));
        scheduler.Register(game);

        scheduler.ScheduleCycle(TestTimestamp);

        Assert.True(game.IsAwaitingExternalEvent);
        Assert.Empty(_executionLog);
        Assert.Equal(1, game.CommandQueue.Count);

        game.ResumeFromExternalEvent();
        scheduler.NotifyCommandsQueued(game);
        scheduler.ScheduleCycle(TestTimestamp);
        Assert.Equal(new[] { "after" }, _executionLog);
    }

    [Fact]
    public void ScheduleCycle_DoesNotExecuteRemovedGameWhenIdIsReused()
    {
        var scheduler = CreateScheduler();
        var oldGame = CreateGame("game-1");
        oldGame.CommandQueue.Enqueue(new LogCommand("old", _executionLog));
        scheduler.Register(oldGame);
        scheduler.Unregister("game-1", GameTerminationReason.FloodQueueOverflow);
        var newGame = CreateGame("game-1");
        newGame.CommandQueue.Enqueue(new LogCommand("new", _executionLog));
        scheduler.Register(newGame);

        scheduler.ScheduleCycle(TestTimestamp);

        Assert.Equal(new[] { "new" }, _executionLog);
    }

    private PriorityRoundRobinScheduler CreateScheduler()
    {
        return CreateSchedulerWithAwaitThreshold(GameWorkerSettings.CreateDefault().MaxExternalAwaitDuration);
    }

    private PriorityRoundRobinScheduler CreateSchedulerWithAwaitThreshold(TimeSpan maxAwaitDuration)
    {
        var settings = new GameWorkerSettings(
            CommandQuantum,
            256,
            100,
            maxAwaitDuration,
            100,
            100);

        return new PriorityRoundRobinScheduler(
            settings,
            new CommandRateLimiter(settings.RateLimitBucketCapacity, settings.RateLimitTokensPerSecond),
            _terminationObserver);
    }

    private Game CreateGame(string gameId, GamePriority priority = GamePriority.Normal)
    {
        return new Game(gameId, priority, new Scope());
    }

    private void QueueCommands(Game game, int commandCount)
    {
        Enumerable
            .Range(0, commandCount)
            .ToList()
            .ForEach(_ => game.CommandQueue.Enqueue(new LogCommand(game.GameId, _executionLog)));
    }

    private sealed class LogCommand(string marker, List<string> executionLog) : ICommand
    {
        public void Execute()
        {
            executionLog.Add(marker);
        }
    }

    private sealed class RecordingGameTerminationObserver : IGameTerminationObserver
    {
        public List<(string GameId, GameTerminationReason Reason)> Terminations { get; } = [];

        public (string GameId, GameTerminationReason Reason)? SingleTermination =>
            Terminations.Count == 1 ? Terminations[0] : null;

        public void NotifyGameTerminated(string gameId, GameTerminationReason terminationReason)
        {
            Terminations.Add((gameId, terminationReason));
        }
    }
}
