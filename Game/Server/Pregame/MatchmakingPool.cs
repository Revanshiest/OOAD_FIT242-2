using System.Collections.Immutable;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class MatchmakingPool : IMatchmakingPoolPort
{
    private readonly IMatchLaunchRulePolicy _launchRulePolicy;
    private readonly WorkerPoolMatchCreationPort _matchCreationPort;
    private readonly MatchRegistry _matchRegistry;
    private readonly DefaultRuleCatalog _ruleCatalog;
    private readonly MatchmakingConfiguration _configuration;
    private readonly AuthDomainEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly object _queueGate = new();

    private ImmutableDictionary<GameRuleSetId, ImmutableArray<MatchmakingEntry>> _queuesByRuleSet =
        ImmutableDictionary<GameRuleSetId, ImmutableArray<MatchmakingEntry>>.Empty;

    public MatchmakingPool(
        IMatchLaunchRulePolicy launchRulePolicy,
        WorkerPoolMatchCreationPort matchCreationPort,
        MatchRegistry matchRegistry,
        DefaultRuleCatalog ruleCatalog,
        MatchmakingConfiguration configuration,
        AuthDomainEventBus eventBus,
        TimeProvider timeProvider)
    {
        _launchRulePolicy = launchRulePolicy ?? throw new ArgumentNullException(nameof(launchRulePolicy));
        _matchCreationPort = matchCreationPort ?? throw new ArgumentNullException(nameof(matchCreationPort));
        _matchRegistry = matchRegistry ?? throw new ArgumentNullException(nameof(matchRegistry));
        _ruleCatalog = ruleCatalog ?? throw new ArgumentNullException(nameof(ruleCatalog));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public int TotalQueuedPlayerCount
    {
        get
        {
            lock (_queueGate)
            {
                return _queuesByRuleSet.Values.Sum(queue => queue.Length);
            }
        }
    }

    public ClientQueuedForMatchEvent Enqueue(EnqueuePlayerInMatchmakingPoolCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_queueGate)
        {
            bool alreadyQueued = _queuesByRuleSet.Values
                .SelectMany(entries => entries)
                .Any(entry => entry.Player.PlayerId == command.Player.PlayerId);
            if (alreadyQueued)
            {
                throw new InvalidOperationException($"Player '{command.Player.PlayerId}' is already queued for matchmaking.");
            }

            ImmutableArray<MatchmakingEntry> currentEntries =
                _queuesByRuleSet.GetValueOrDefault(command.RuleSetId, []);
            MatchmakingEntry entry = new(command.Player, command.RuleSetId, now);
            _queuesByRuleSet = _queuesByRuleSet.SetItem(command.RuleSetId, [.. currentEntries, entry]);
        }

        ClientQueuedForMatchEvent queuedEvent = new(
            command.Player.PlayerId,
            command.Player.SessionId,
            command.RuleSetId,
            now);
        _eventBus.Publish(queuedEvent);
        return queuedEvent;
    }

    public PregameResult<MatchmakingSearchStatus> StartSearch(OrderStartGameCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (_ruleCatalog.TryGetPreset(command.RuleSetId).Match(_ => false, () => true))
        {
            return PregameResult<MatchmakingSearchStatus>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{command.RuleSetId}' was not found.");
        }

        Option<MatchRecord> activeMatch = _matchRegistry.FindActiveMatchForPlayer(command.Player.PlayerId);
        if (activeMatch.IsSome)
        {
            return PregameResult<MatchmakingSearchStatus>.Fail(
                PregameErrorCode.PlayerAlreadyInMatch,
                "Player is already participating in an active match.");
        }

        lock (_queueGate)
        {
            bool isAlreadyQueued = _queuesByRuleSet.Values
                .SelectMany(entries => entries)
                .Any(entry => entry.Player.PlayerId == command.Player.PlayerId);
            if (isAlreadyQueued)
            {
                return PregameResult<MatchmakingSearchStatus>.Fail(
                    PregameErrorCode.PlayerAlreadyQueued,
                    "Player is already waiting in the matchmaking queue.");
            }
        }

        _eventBus.Publish(new MatchSearchStartedEvent(
            command.Player.PlayerId,
            command.Player.SessionId,
            command.RuleSetId,
            _timeProvider.GetUtcNow()));

        _ = Enqueue(new EnqueuePlayerInMatchmakingPoolCommand(command.Player, command.RuleSetId));

        Option<EnterMatchCommand> pendingLaunch = TryDequeueMatchCommand(command.RuleSetId);
        return pendingLaunch.Match(
            launchCommand => LaunchPairedMatch(launchCommand),
            () => PregameResult<MatchmakingSearchStatus>.Success(GetStatus(command.Player)));
    }

    public PregameResult<MatchmakingSearchStatus> StartBotTrainingMatch(
        AuthenticatedPlayerContext player,
        GameRuleSetId ruleSetId)
    {
        ArgumentNullException.ThrowIfNull(player);

        if (_ruleCatalog.TryGetPreset(ruleSetId).Match(_ => false, () => true))
        {
            return PregameResult<MatchmakingSearchStatus>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{ruleSetId}' was not found.");
        }

        ClearPlayerSearch(player.PlayerId);
        return LaunchBotMatch(player, ruleSetId).Map(matchRecord =>
            new MatchmakingSearchStatus(
                "Matched",
                matchRecord.RuleSetId,
                matchRecord.CreatedAtUtc,
                matchRecord.MatchId,
                true,
                0,
                0,
                false));
    }

    public PregameResult<bool> CancelSearch(AuthenticatedPlayerContext player)
    {
        ArgumentNullException.ThrowIfNull(player);

        bool removed = ClearPlayerSearch(player.PlayerId);
        return removed
            ? PregameResult<bool>.Success(true)
            : PregameResult<bool>.Fail(PregameErrorCode.PlayerNotQueued, "Player is not currently queued.");
    }

    public bool ClearPlayerSearch(PlayerId playerId)
    {
        lock (_queueGate)
        {
            bool existed = _queuesByRuleSet.Values
                .SelectMany(entries => entries)
                .Any(entry => entry.Player.PlayerId == playerId);
            if (!existed)
            {
                return false;
            }

            _queuesByRuleSet = _queuesByRuleSet
                .Select(pair => new KeyValuePair<GameRuleSetId, ImmutableArray<MatchmakingEntry>>(
                    pair.Key,
                    pair.Value.Where(entry => entry.Player.PlayerId != playerId).ToImmutableArray()))
                .Where(pair => pair.Value.Length > 0)
                .ToImmutableDictionary();
            return true;
        }
    }

    public MatchmakingSearchStatus GetStatus(AuthenticatedPlayerContext player)
    {
        ArgumentNullException.ThrowIfNull(player);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Option<MatchRecord> activeMatch = _matchRegistry.FindActiveMatchForPlayer(player.PlayerId);
        if (activeMatch.IsSome)
        {
            MatchRecord match = activeMatch.GetValueOrDefault(null!);
            return new MatchmakingSearchStatus(
                "Matched",
                match.RuleSetId,
                match.CreatedAtUtc,
                match.MatchId,
                match.IncludesBot,
                0,
                0,
                false);
        }

        lock (_queueGate)
        {
            var queuedItem = _queuesByRuleSet
                .SelectMany(pair => pair.Value.Select((entry, index) => new { pair.Key, Entry = entry, Position = index + 1 }))
                .FirstOrDefault(item => item.Entry.Player.PlayerId == player.PlayerId);

            if (queuedItem is null)
            {
                return new MatchmakingSearchStatus("Idle", null, null, null, false, 0, 0, false);
            }

            int elapsedSeconds = Math.Max(0, (int)(now - queuedItem.Entry.EnqueuedAtUtc).TotalSeconds);
            bool fallbackEligible = now - queuedItem.Entry.EnqueuedAtUtc >= _configuration.BotFallbackTimeout;
            return new MatchmakingSearchStatus(
                "Queued",
                queuedItem.Key,
                queuedItem.Entry.EnqueuedAtUtc,
                null,
                false,
                queuedItem.Position,
                elapsedSeconds,
                fallbackEligible);
        }
    }

    public ImmutableArray<MatchRecord> ProcessBotFallbacks()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        ImmutableArray<MatchmakingEntry> expiredEntries;

        lock (_queueGate)
        {
            expiredEntries = _queuesByRuleSet.Values
                .SelectMany(entries => entries)
                .Where(entry => now - entry.EnqueuedAtUtc >= _configuration.BotFallbackTimeout && IsBotFallbackEnabled(entry.RuleSetId))
                .ToImmutableArray();

            if (expiredEntries.Length == 0)
            {
                return [];
            }

            ImmutableHashSet<PlayerId> expiredIds = expiredEntries
                .Select(entry => entry.Player.PlayerId)
                .ToImmutableHashSet();
            _queuesByRuleSet = _queuesByRuleSet
                .Select(pair => new KeyValuePair<GameRuleSetId, ImmutableArray<MatchmakingEntry>>(
                    pair.Key,
                    pair.Value.Where(entry => !expiredIds.Contains(entry.Player.PlayerId)).ToImmutableArray()))
                .Where(pair => pair.Value.Length > 0)
                .ToImmutableDictionary();
        }

        return expiredEntries
            .Select(entry => LaunchBotMatch(entry.Player, entry.RuleSetId))
            .Where(result => result.IsSuccess)
            .Select(result => result.Match(match => match, _ => throw new InvalidOperationException("Unreachable failure.")))
            .ToImmutableArray();
    }

    private Option<EnterMatchCommand> TryDequeueMatchCommand(GameRuleSetId ruleSetId)
    {
        lock (_queueGate)
        {
            if (!_queuesByRuleSet.TryGetValue(ruleSetId, out ImmutableArray<MatchmakingEntry> entries))
            {
                return Option<EnterMatchCommand>.None;
            }

            ImmutableArray<AuthenticatedPlayerContext> players = entries
                .Select(entry => entry.Player)
                .ToImmutableArray();
            Option<EnterMatchCommand> decision = _launchRulePolicy.Evaluate(ruleSetId, players);

            return decision.Match(
                command =>
                {
                    ImmutableHashSet<PlayerId> matchedIds = command.Players
                        .Select(player => player.PlayerId)
                        .ToImmutableHashSet();
                    ImmutableArray<MatchmakingEntry> remainingEntries = entries
                        .Where(entry => !matchedIds.Contains(entry.Player.PlayerId))
                        .ToImmutableArray();
                    _queuesByRuleSet = remainingEntries.Length == 0
                        ? _queuesByRuleSet.Remove(ruleSetId)
                        : _queuesByRuleSet.SetItem(ruleSetId, remainingEntries);
                    return Option<EnterMatchCommand>.Some(command);
                },
                () => Option<EnterMatchCommand>.None);
        }
    }

    private PregameResult<MatchmakingSearchStatus> LaunchPairedMatch(EnterMatchCommand command)
    {
        ImmutableArray<PlayerId> playerIds = command.Players
            .Select(player => player.PlayerId)
            .ToImmutableArray();
        _eventBus.Publish(new PlayersLaunchedIntoMatchEvent(
            command.MatchId,
            playerIds,
            command.RuleSetId,
            _timeProvider.GetUtcNow()));

        return _matchCreationPort
            .CreateAndLaunchMatch(command, [], _ruleCatalog.BuildEffectiveRuleSet(command.RuleSetId, []))
            .Map(matchRecord => new MatchmakingSearchStatus(
                "Matched",
                matchRecord.RuleSetId,
                matchRecord.CreatedAtUtc,
                matchRecord.MatchId,
                false,
                0,
                0,
                false));
    }

    private PregameResult<MatchRecord> LaunchBotMatch(AuthenticatedPlayerContext player, GameRuleSetId ruleSetId)
    {
        string suffix = Guid.NewGuid().ToString("N")[..8];
        PlayerId botPlayerId = PlayerId.Parse($"bot-{suffix}");
        AuthenticatedPlayerContext botContext = new(
            botPlayerId,
            SessionId.New(),
            _timeProvider.GetUtcNow().AddHours(1));
        MatchId matchId = MatchId.New();
        EnterMatchCommand command = new(matchId, [player, botContext], ruleSetId);

        _eventBus.Publish(new PlayersLaunchedIntoMatchEvent(
            matchId,
            [player.PlayerId, botPlayerId],
            ruleSetId,
            _timeProvider.GetUtcNow()));

        return _matchCreationPort.CreateAndLaunchMatch(
            command,
            [botPlayerId],
            _ruleCatalog.BuildRuleSetForPlayer(ruleSetId, player.PlayerId));
    }

    private bool IsBotFallbackEnabled(GameRuleSetId ruleSetId)
    {
        GameRuleSet ruleSet = _ruleCatalog.BuildEffectiveRuleSet(ruleSetId);
        GameRuleDefinition? rule = ruleSet.Rules.FirstOrDefault(
            item => string.Equals(item.RuleId, DefaultRuleCatalog.BotFallbackRuleId, StringComparison.OrdinalIgnoreCase));
        return rule is null || !string.Equals(rule.Value, "false", StringComparison.OrdinalIgnoreCase);
    }
}
