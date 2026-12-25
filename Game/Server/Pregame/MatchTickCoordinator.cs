using System.Collections.Immutable;
using System.Text.Json;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Messaging;
using GameServer.Routing;

namespace GameServer.Pregame;

public sealed class MatchTickCoordinator : IDisposable
{
    private readonly MatchRegistry _matchRegistry;
    private readonly MatchmakingPool _matchmakingPool;
    private readonly WorkerPoolMatchCreationPort _matchCreationPort;
    private readonly PrimaryRouter _primaryRouter;
    private readonly SimpleBotController _botController;
    private readonly MatchmakingConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly object _lifecycleLock = new();

    private CancellationTokenSource? _cancellationSource;
    private Task? _loopTask;

    public MatchTickCoordinator(
        MatchRegistry matchRegistry,
        MatchmakingPool matchmakingPool,
        WorkerPoolMatchCreationPort matchCreationPort,
        PrimaryRouter primaryRouter,
        SimpleBotController botController,
        MatchmakingConfiguration configuration,
        TimeProvider timeProvider)
    {
        _matchRegistry = matchRegistry ?? throw new ArgumentNullException(nameof(matchRegistry));
        _matchmakingPool = matchmakingPool ?? throw new ArgumentNullException(nameof(matchmakingPool));
        _matchCreationPort = matchCreationPort ?? throw new ArgumentNullException(nameof(matchCreationPort));
        _primaryRouter = primaryRouter ?? throw new ArgumentNullException(nameof(primaryRouter));
        _botController = botController ?? throw new ArgumentNullException(nameof(botController));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
            {
                return _loopTask is not null && !_loopTask.IsCompleted;
            }
        }
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_loopTask is not null && !_loopTask.IsCompleted)
            {
                return;
            }

            _cancellationSource = new CancellationTokenSource();
            CancellationToken token = _cancellationSource.Token;
            _loopTask = Task.Run(() => RunTimerLoopAsync(token), token);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? sourceToCancel;
        Task? taskToWait;
        lock (_lifecycleLock)
        {
            sourceToCancel = _cancellationSource;
            taskToWait = _loopTask;
            _cancellationSource = null;
            _loopTask = null;
        }

        if (sourceToCancel is null)
        {
            return;
        }

        sourceToCancel.Cancel();
        try
        {
            taskToWait?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            sourceToCancel.Dispose();
        }
    }

    public int ExecuteSingleTick()
    {
        _ = _matchmakingPool.ProcessBotFallbacks();
        ImmutableArray<MatchRecord> activeMatches = _matchRegistry.GetActiveMatches();

        return activeMatches.Aggregate(0, (dispatchedCount, matchRecord) =>
        {
            int routingKey = WorkerPoolMatchCreationPort.ComputeRoutingKey(matchRecord.MatchId);
            DispatchBotCommands(matchRecord, routingKey);

            string tickPayload = JsonSerializer.Serialize(new { matchId = matchRecord.MatchId.ToString() });
            InboundMessage tickMessage = new(
                routingKey,
                matchRecord.MatchId.ToString(),
                string.Empty,
                CombatCommandNames.ServerAdvanceTick,
                tickPayload);

            MessageDispatchResult result = _primaryRouter.TryDispatch(tickMessage);
            return result.IsEnqueued ? dispatchedCount + 1 : dispatchedCount;
        });
    }

    public void HandleMatchCompleted(MatchCompletionEvent completionEvent)
    {
        ArgumentNullException.ThrowIfNull(completionEvent);

        _ = _matchRegistry.CompleteMatch(
            completionEvent.MatchId,
            completionEvent.WinnerPlayerId,
            completionEvent.CompletionReason,
            _timeProvider.GetUtcNow());

        _ = _matchRegistry.TryGetMatch(completionEvent.MatchId).Match(
            matchRecord => matchRecord.Participants
                .Where(participant => !participant.IsBot)
                .Aggregate(0, (count, participant) =>
                {
                    _ = _matchmakingPool.ClearPlayerSearch(participant.PlayerId);
                    return count + 1;
                }),
            () => 0);
    }

    public void Dispose() => Stop();

    private async Task RunTimerLoopAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(_configuration.MatchTickInterval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    _ = ExecuteSingleTick();
                }
                catch (Exception exception)
                {
                    global::Game.OperationFailures.Record("pregame.tick", exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void DispatchBotCommands(MatchRecord matchRecord, int routingKey)
    {
        IReadOnlyGameScope? scope = _matchCreationPort.TryGetMatchScope(matchRecord.MatchId);
        if (scope is null)
        {
            return;
        }

        _ = matchRecord.Participants
            .Where(participant => participant.IsBot)
            .SelectMany(botParticipant => _botController.ComputeCommands(
                scope,
                botParticipant.PlayerId,
                botParticipant.ShipId,
                matchRecord.MatchId,
                routingKey))
            .Aggregate(0, (count, botMessage) =>
            {
                _ = _primaryRouter.TryDispatch(botMessage);
                return count + 1;
            });
    }
}
