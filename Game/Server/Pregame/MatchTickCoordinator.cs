using GameServer.Workers;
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
    private readonly IMatchScopeReader _matchCreationPort;
    private readonly PrimaryRouter _primaryRouter;
    private readonly IBotController _botController;
    private readonly MatchmakingConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly object _lifecycleLock = new();

    private ITimer? _timer;
    private readonly ICommandFailureHandler _failures;

    public MatchTickCoordinator(
        MatchRegistry matchRegistry,
        MatchmakingPool matchmakingPool,
        IMatchScopeReader matchCreationPort,
        PrimaryRouter primaryRouter,
        IBotController botController,
        MatchmakingConfiguration configuration,
        TimeProvider timeProvider, ICommandFailureHandler? failures = null)
    {
        _failures = failures ?? new CommandFailureDispatcher();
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
        get { lock (_lifecycleLock) return _timer is not null; }
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_timer is not null) return;
            ITimer? timer = null;
            timer = _timeProvider.CreateTimer(_ => Run(timer!), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer = timer;
            timer.Change(_configuration.MatchTickInterval, Timeout.InfiniteTimeSpan);
        }
    }

    private void Run(ITimer timer)
    {
        lock (_lifecycleLock)
        {
            if (!ReferenceEquals(_timer, timer)) return;
            try
            {
                ExecuteSingleTick();
            }
            catch (Exception exception)
            {
                global::Game.OperationFailures.Record("matches.schedule", exception);
            }
            finally
            {
                if (ReferenceEquals(_timer, timer))
                    timer.Change(_configuration.MatchTickInterval, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    public int ExecuteSingleTick()
    {
        _matchmakingPool.ProcessBotFallbacks();
        return _matchRegistry.GetActiveMatches().Count(TryAdvance);
    }

    private bool TryAdvance(MatchRecord match)
    {
        var tick = new DispatchMatchTick(this, match);
        try
        {
            tick.Execute();
            return tick.Enqueued;
        }
        catch (Exception exception)
        {
            Action<ICommand, Exception> handle = _failures.Handle;
            global::Game.OperationFailures.Notify(handle, recover => recover(tick, exception));
            return false;
        }
    }

    private sealed class DispatchMatchTick(MatchTickCoordinator owner, MatchRecord match) : ICommand
    {
        public bool Enqueued { get; private set; }
        public void Execute() => Enqueued = owner.Dispatch(match);
    }

    private bool Dispatch(MatchRecord matchRecord)
    {
            int routingKey = WorkerMatchLauncher.ComputeRoutingKey(matchRecord.MatchId);
            DispatchBotCommands(matchRecord, routingKey);

            string tickPayload = JsonSerializer.Serialize(new { matchId = matchRecord.MatchId.ToString() });
            InboundMessage tickMessage = new(
                routingKey,
                matchRecord.MatchId.ToString(),
                string.Empty,
                CombatCommandNames.ServerAdvanceTick,
                tickPayload);

            MessageDispatchResult result = _primaryRouter.TryDispatch(tickMessage);
            return result.IsEnqueued;
    }

    public void HandleMatchCompleted(MatchCompletionEvent completionEvent)
    {
        ArgumentNullException.ThrowIfNull(completionEvent);

        _ = _matchRegistry.CompleteMatch(
            completionEvent.MatchId,
            completionEvent.WinnerPlayerId,
            completionEvent.CompletionReason,
            _timeProvider.GetUtcNow(), completionEvent.WinnerPlayerIds, completionEvent.FinalTick);
    }

    public void Dispose() => Stop();

    private void DispatchBotCommands(MatchRecord matchRecord, int routingKey)
    {
        IReadOnlyGameScope? scope = _matchCreationPort.TryGetMatchScope(matchRecord.MatchId);
        if (scope is null)
        {
            return;
        }

        var commands = matchRecord.Participants
            .Where(participant => participant.IsBot)
            .SelectMany(botParticipant => _botController.ComputeCommands(
                scope,
                botParticipant.PlayerId,
                botParticipant.ShipId,
                matchRecord.MatchId,
                routingKey))
            .ToArray();
        Array.ForEach(commands, message => _primaryRouter.TryDispatch(message));
    }
}
