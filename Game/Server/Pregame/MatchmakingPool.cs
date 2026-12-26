using System.Collections.Immutable;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class MatchmakingPool : IMatchmakingPoolPort
{
    private readonly Func<AuthenticatedPlayerContext, DateTimeOffset, TrainingRoster> _training;
    private readonly IMatchLaunchRulePolicy _launchRulePolicy;
    private readonly IMatchLauncher _matchCreationPort;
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
        IMatchLauncher matchCreationPort,
        MatchRegistry matchRegistry,
        DefaultRuleCatalog ruleCatalog,
        MatchmakingConfiguration configuration,
        AuthDomainEventBus eventBus,
        TimeProvider timeProvider, Func<AuthenticatedPlayerContext, DateTimeOffset, TrainingRoster> training)
    {
        _training = training;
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

        var queued = TryEnqueue(command) ?? throw new InvalidOperationException("Player is already queued.");
        _eventBus.Publish(queued);
        return queued;
    }

    private ClientQueuedForMatchEvent? TryEnqueue(EnqueuePlayerInMatchmakingPoolCommand command)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_queueGate)
        {
            bool alreadyQueued = _queuesByRuleSet.Values
                .SelectMany(entries => entries)
                .Any(entry => entry.Player.PlayerId == command.Player.PlayerId);
            if (alreadyQueued)
            {
                return null;
            }

            ImmutableArray<MatchmakingEntry> currentEntries =
                _queuesByRuleSet.GetValueOrDefault(command.RuleSetId, []);
            MatchmakingEntry entry = new(command.Player, command.RuleSetId, now);
            _queuesByRuleSet = _queuesByRuleSet.SetItem(command.RuleSetId, [.. currentEntries, entry]);
        }

        return new(
            command.Player.PlayerId,
            command.Player.SessionId,
            command.RuleSetId,
            now);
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

        var queued = TryEnqueue(new(command.Player, command.RuleSetId));
        if (queued is null)
        {
            return PregameResult<MatchmakingSearchStatus>.Fail(
                PregameErrorCode.PlayerAlreadyQueued, "Player is already waiting in the matchmaking queue.");
        }

        _eventBus.Publish(new MatchSearchStartedEvent(
            command.Player.PlayerId,
            command.Player.SessionId,
            command.RuleSetId,
            _timeProvider.GetUtcNow()));

        _eventBus.Publish(queued);
        Option<EnterMatchCommand> pendingLaunch = SelectMatch(command.RuleSetId);
        return pendingLaunch.Match(
            launchCommand => LaunchMatch(launchCommand).Map(_ => GetStatus(command.Player)),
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

    public bool ClearPlayerSearch(PlayerId playerId) => RemovePlayers([playerId]);

    internal void ClearSearches(ImmutableArray<AuthenticatedPlayerContext> players) =>
        RemovePlayers(players.Select(player => player.PlayerId).ToImmutableHashSet());

    private bool RemovePlayers(ImmutableHashSet<PlayerId> players)
    {
        lock (_queueGate)
        {
            bool existed = _queuesByRuleSet.Values
                .SelectMany(entries => entries)
                .Any(entry => players.Contains(entry.Player.PlayerId));
            if (!existed)
            {
                return false;
            }

            _queuesByRuleSet = _queuesByRuleSet
                .Select(pair => new KeyValuePair<GameRuleSetId, ImmutableArray<MatchmakingEntry>>(
                    pair.Key,
                    pair.Value.Where(entry => !players.Contains(entry.Player.PlayerId)).ToImmutableArray()))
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
            bool fallbackEligible = IsBotFallbackEnabled(queuedItem.Entry) && now - queuedItem.Entry.EnqueuedAtUtc >= _configuration.BotFallbackTimeout;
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
                .Where(entry => now - entry.EnqueuedAtUtc >= _configuration.BotFallbackTimeout && IsBotFallbackEnabled(entry))
                .ToImmutableArray();

        }

        return expiredEntries
            .Select(entry => LaunchBotMatch(entry.Player, entry.RuleSetId))
            .Where(result => result.IsSuccess)
            .Select(result => result.Match(match => match, _ => throw new InvalidOperationException("Unreachable failure.")))
            .ToImmutableArray();
    }

    internal Option<EnterMatchCommand> SelectLineup(GameRuleSetId id, ImmutableArray<AuthenticatedPlayerContext> players) =>
        _launchRulePolicy.Evaluate(id, players);

    private Option<EnterMatchCommand> SelectMatch(GameRuleSetId ruleSetId)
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
            return SelectLineup(ruleSetId, players);
        }
    }

    private PregameResult<MatchRecord> LaunchMatch(EnterMatchCommand command) =>
        _matchCreationPort.CreateAndLaunchMatch(command, [], _ruleCatalog.BuildEffectiveRuleSet(command.RuleSetId))
            .Map(match =>
            {
                ClearSearches(command.Players);
                return match;
            });

    private PregameResult<MatchRecord> LaunchBotMatch(AuthenticatedPlayerContext player, GameRuleSetId ruleSetId)
    {
        var roster = _training(player, _timeProvider.GetUtcNow());
        EnterMatchCommand command = new(MatchId.New(), roster.Players, ruleSetId);
        return _matchCreationPort.CreateAndLaunchMatch(command, roster.Bots,
            _ruleCatalog.BuildRuleSetForPlayer(ruleSetId, player.PlayerId)).Map(match =>
            {
                ClearPlayerSearch(player.PlayerId);
                return match;
            });
    }

    private bool IsBotFallbackEnabled(MatchmakingEntry entry)
    {
        var ruleSet = _ruleCatalog.BuildRuleSetForPlayer(entry.RuleSetId, entry.Player.PlayerId);
        GameRuleDefinition? rule = ruleSet.Rules.FirstOrDefault(
            item => string.Equals(item.RuleId, DefaultRuleCatalog.BotFallbackRuleId, StringComparison.OrdinalIgnoreCase));
        return rule is null || !string.Equals(rule.Value, "false", StringComparison.OrdinalIgnoreCase);
    }
}
