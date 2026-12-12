namespace GameServer.Workers;

using System.Collections.Frozen;
using GameServer.Games;
using GameServer.Messaging;
using Game = GameServer.Games.Game;

public sealed class PriorityRoundRobinScheduler : IGameScheduler
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Game> _gamesById = new();
    private readonly HashSet<string> _readyGameIds = new();
    private readonly Queue<Game> _readyHighPriorityGames = new();
    private readonly Queue<Game> _readyNormalPriorityGames = new();
    private readonly FrozenDictionary<GamePriority, Queue<Game>> _readyRingsByPriority;
    private readonly GameWorkerSettings _settings;
    private readonly IGameRateLimiter _rateLimiter;
    private readonly IGameTerminationObserver _terminationObserver;
    private readonly ICommandFailureHandler _failureHandler;

    public event Action<ICommand, Exception>? CommandExecutionFailed;

    public PriorityRoundRobinScheduler(
        GameWorkerSettings settings,
        IGameRateLimiter rateLimiter,
        IGameTerminationObserver terminationObserver,
        ICommandFailureHandler? failureHandler = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rateLimiter);
        ArgumentNullException.ThrowIfNull(terminationObserver);

        _settings = settings;
        _rateLimiter = rateLimiter;
        _terminationObserver = terminationObserver;
        _failureHandler = failureHandler ?? new CommandFailureDispatcher();
        _readyRingsByPriority = new Dictionary<GamePriority, Queue<Game>>
        {
            [GamePriority.High] = _readyHighPriorityGames,
            [GamePriority.Normal] = _readyNormalPriorityGames
        }.ToFrozenDictionary();
    }

    public int RegisteredGameCount => _gamesById.Count;

    public int ReadyGameCount => _readyGameIds.Count;

    public int TotalQueuedCommandCount => _gamesById.Values.Sum(game => game.CommandQueue.Count);

    public bool HasReadyCommands => ReadyGameCount > 0;

    public IReadOnlyCollection<string> RegisteredGameIds => _gamesById.Keys.ToArray();

    public void Register(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!_readyRingsByPriority.ContainsKey(game.Priority))
        {
            throw new ArgumentOutOfRangeException(nameof(game), game.Priority, "Game priority is not supported.");
        }

        if (!_gamesById.TryAdd(game.GameId, game))
        {
            throw new InvalidOperationException($"Game '{game.GameId}' is already registered in the scheduler.");
        }

        NotifyCommandsQueued(game);
    }

    public Game? FindGame(string gameId)
    {
        return _gamesById.GetValueOrDefault(gameId);
    }

    public void NotifyCommandsQueued(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);

        if (IsRegistered(game) && game.HasReadyCommands)
        {
            EnqueueReadyInto(_readyRingsByPriority[game.Priority], game);
        }
    }

    private bool IsRegistered(Game game) => ReferenceEquals(_gamesById.GetValueOrDefault(game.GameId), game);

    public ScheduleOutcome ScheduleCycle(DateTimeOffset currentTime)
    {
        var terminatedGameIds = TerminateExpiredAwaitingGames(currentTime);

        var highSnapshot = DrainRingSnapshot(_readyHighPriorityGames);
        var normalSnapshot = DrainRingSnapshot(_readyNormalPriorityGames);

        int highPriorityIndex = 0;
        int normalPriorityIndex = 0;
        int dispatchedCommandCount = 0;
        int failedCommandCount = 0;

        const int HighToNormalRatio = 3;

        while (highPriorityIndex < highSnapshot.Length || normalPriorityIndex < normalSnapshot.Length)
        {
            int highPriorityBatchCount = 0;
            while (highPriorityIndex < highSnapshot.Length && (highPriorityBatchCount < HighToNormalRatio || normalPriorityIndex >= normalSnapshot.Length))
            {
                var (dispatched, failed) = ActivateGame(highSnapshot[highPriorityIndex++], currentTime, _readyHighPriorityGames);
                dispatchedCommandCount += dispatched;
                failedCommandCount += failed;
                highPriorityBatchCount++;
            }

            if (normalPriorityIndex < normalSnapshot.Length)
            {
                var (dispatched, failed) = ActivateGame(normalSnapshot[normalPriorityIndex++], currentTime, _readyNormalPriorityGames);
                dispatchedCommandCount += dispatched;
                failedCommandCount += failed;
            }
        }

        return new ScheduleOutcome(
            dispatchedCommandCount,
            failedCommandCount,
            terminatedGameIds);
    }

    private Game[] DrainRingSnapshot(Queue<Game> readyRing)
    {
        var ringSnapshot = readyRing.ToArray();
        readyRing.Clear();
        foreach (var game in ringSnapshot)
        {
            if (IsRegistered(game))
            {
                _readyGameIds.Remove(game.GameId);
            }
        }
        return ringSnapshot;
    }

    public void Unregister(string gameId, GameTerminationReason terminationReason)
    {
        if (!_gamesById.TryRemove(gameId, out _))
        {
            throw new KeyNotFoundException($"Game '{gameId}' is not registered in the scheduler.");
        }

        _readyGameIds.Remove(gameId);
        Action<string, GameTerminationReason> notify = _terminationObserver.NotifyGameTerminated;
        global::Game.OperationFailures.Notify(notify, observer => observer(gameId, terminationReason));
    }

    private IReadOnlyList<string> TerminateExpiredAwaitingGames(DateTimeOffset currentTime)
    {
        var expiredGameIds = _gamesById.Values
            .Where(game => game.HasAwaitExpired(currentTime, _settings.MaxExternalAwaitDuration))
            .Select(game => game.GameId)
            .ToList();

        foreach (var gameId in expiredGameIds)
        {
            Unregister(gameId, GameTerminationReason.WatchdogAwaitTimeout);
        }

        return expiredGameIds;
    }

    private (int DispatchedCommandCount, int FailedCommandCount) ActivateGame(
        Game game, DateTimeOffset currentTime, Queue<Game> readyRing)
    {
        try
        {
            return ServeGame(game, currentTime, readyRing);
        }
        catch (Exception exception)
        {
            global::Game.OperationFailures.Record("game.schedule", exception, game.GameId);
            if (IsRegistered(game) && game.HasReadyCommands)
            {
                EnqueueReadyInto(readyRing, game);
            }
            return (0, 0);
        }
    }

    private (int DispatchedCommandCount, int FailedCommandCount) ServeGame(Game game, DateTimeOffset currentTime, Queue<Game> readyRing)
    {
        if (!IsRegistered(game) || !game.CanExecuteCommands)
        {
            return (0, 0);
        }

        if (_rateLimiter.TryAdmit(game.GameId, currentTime))
        {
            return ExecuteGameBatch(game, readyRing);
        }

        EnqueueReadyInto(readyRing, game);
        return (0, 0);
    }

    private (int DispatchedCommandCount, int FailedCommandCount) ExecuteGameBatch(Game game, Queue<Game> readyRing)
    {
        var result = game.ExecuteBatch(
            _settings.CommandQuantumPerGameActivation,
            ReportCommandFailure);

        if (game.HasReadyCommands)
        {
            EnqueueReadyInto(readyRing, game);
        }

        return result;
    }

    private void ReportCommandFailure(ICommand command, Exception exception)
    {
        Action<ICommand, Exception> handle = _failureHandler.Handle;
        global::Game.OperationFailures.Notify(handle, observer => observer(command, exception));
        global::Game.OperationFailures.Notify(CommandExecutionFailed, observer => observer(command, exception));
    }

    private void EnqueueReadyInto(Queue<Game> readyRing, Game game)
    {
        if (_readyGameIds.Add(game.GameId))
        {
            readyRing.Enqueue(game);
        }
    }
}
