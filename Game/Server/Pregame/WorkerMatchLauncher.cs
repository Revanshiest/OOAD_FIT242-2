using System.Collections.Immutable;
using System.Text.Json;
using Game;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Messaging;
using GameServer.Routing;
using GameServer.Scaling;

namespace GameServer.Pregame;

public sealed class WorkerMatchLauncher : IMatchCreationPort, IMatchLauncher, IMatchScopeReader
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public MatchInitialization Initialization { get; } = new(TimeSpan.FromSeconds(3));
    private readonly WorkerPool _workerPool;
    private readonly PrimaryRouter _primaryRouter;
    private readonly MatchRegistry _matchRegistry;
    private readonly DefaultRuleCatalog _ruleCatalog;
    private readonly MatchSetup _setup;
    private readonly AuthDomainEventBus _eventBus;
    private readonly TimeProvider _timeProvider;

    public WorkerMatchLauncher(
        WorkerPool workerPool,
        PrimaryRouter primaryRouter,
        MatchRegistry matchRegistry,
        DefaultRuleCatalog ruleCatalog,
        MatchmakingConfiguration configuration,
        AuthDomainEventBus eventBus,
        TimeProvider timeProvider, MatchMode mode)
    {
        _workerPool = workerPool ?? throw new ArgumentNullException(nameof(workerPool));
        _primaryRouter = primaryRouter ?? throw new ArgumentNullException(nameof(primaryRouter));
        _matchRegistry = matchRegistry ?? throw new ArgumentNullException(nameof(matchRegistry));
        _ruleCatalog = ruleCatalog ?? throw new ArgumentNullException(nameof(ruleCatalog));
        _setup = new MatchSetup(configuration, mode);
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public MatchCreationStartedEvent StartMatch(StartMatchWithPlayersCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        MatchCreationStartedEvent creationEvent = new(
            command.MatchId,
            command.PlayerIds,
            command.RuleSetId,
            _timeProvider.GetUtcNow());
        _eventBus.Publish(creationEvent);
        return creationEvent;
    }

    public GameRulesRetrievedEvent GetRules(GetGameRulesCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        GameRuleSet effectiveRuleSet = _ruleCatalog.BuildEffectiveRuleSet(command.RuleSetId);
        GameRulesRetrievedEvent rulesEvent = new(
            command.MatchId,
            effectiveRuleSet,
            _timeProvider.GetUtcNow());
        _eventBus.Publish(rulesEvent);
        return rulesEvent;
    }

    public PregameResult<MatchRecord> CreateAndLaunchMatch(
        EnterMatchCommand command,
        ImmutableArray<PlayerId> botPlayerIds,
        GameRuleSet? explicitRuleSet = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        return _matchRegistry.Reserve(command, () => Start(command, botPlayerIds, explicitRuleSet)).Map(match =>
        {
            _eventBus.Publish(new PlayersLaunchedIntoMatchEvent(match.MatchId,
                match.Participants.Select(item => item.PlayerId).ToImmutableArray(), match.RuleSetId, _timeProvider.GetUtcNow()));
            return match;
        });
    }

    private PregameResult<MatchRecord> Start(EnterMatchCommand command, ImmutableArray<PlayerId> botPlayerIds,
        GameRuleSet? explicitRuleSet)
    {
        if (_workerPool.WorkerCount == 0)
        {
            return PregameResult<MatchRecord>.Fail(
                PregameErrorCode.NoWorkersAvailable,
                "No active worker threads are available to host the match.");
        }

        ImmutableArray<PlayerId> playerIds = command.Players
            .Select(player => player.PlayerId)
            .ToImmutableArray();

        _ = StartMatch(new StartMatchWithPlayersCommand(command.MatchId, playerIds, command.RuleSetId));
        GameRuleSet ruleSet = explicitRuleSet
            ?? GetRules(new GetGameRulesCommand(command.MatchId, command.RuleSetId)).RuleSet;
        if (explicitRuleSet is not null)
        {
            _eventBus.Publish(new GameRulesRetrievedEvent(
                command.MatchId,
                explicitRuleSet,
                _timeProvider.GetUtcNow()));
        }
        var participants = _setup.CreateParticipants(command.Players, botPlayerIds);
        var initializationPayload = _setup.CreatePayload(command.MatchId, participants, ruleSet);

        int routingKey = ComputeRoutingKey(command.MatchId);
        InboundMessage initMessage = new(
            routingKey,
            command.MatchId.ToString(),
            string.Empty,
            CombatCommandNames.ServerInitializeMatch,
            JsonSerializer.Serialize(initializationPayload, SerializerOptions));

        int? threadId = Initialization.Dispatch(command.MatchId, () => _primaryRouter.TryDispatch(initMessage));
        if (threadId is null)
        {
            return PregameResult<MatchRecord>.Fail(
                PregameErrorCode.NoWorkersAvailable,
                "Match initialization was not confirmed.");
        }

        MatchRecord matchRecord = new(
            command.MatchId,
            command.RuleSetId,
            ruleSet,
            participants,
            MatchStatus.Active,
            threadId.Value,
            _timeProvider.GetUtcNow(),
            MaxTicks: initializationPayload.Parameters.MaxTicks);

        return PregameResult<MatchRecord>.Success(matchRecord);
    }

    public IReadOnlyGameScope? TryGetMatchScope(MatchId matchId) =>
        _matchRegistry.TryGetMatch(matchId).Match(
            match => _workerPool.TryGetGameScope(_primaryRouter.ReshardingTable.ResolveRoute(matchId.ToString()) ?? match.ThreadId, matchId.ToString()),
            () => null);

    public IReadOnlyGameScope? TryGetGameScopeById(string gameId)
    {
        if (Guid.TryParse(gameId, out Guid matchGuid))
        {
            IReadOnlyGameScope? matchScope = TryGetMatchScope(new MatchId(matchGuid));
            if (matchScope is not null)
            {
                return matchScope;
            }
        }

        int? threadId = _primaryRouter.ReshardingTable.ResolveRoute(gameId);
        return threadId is { } resolvedThreadId
            ? _workerPool.TryGetGameScope(resolvedThreadId, gameId)
            : null;
    }

    public static int ComputeRoutingKey(MatchId matchId) =>
        matchId.Value.GetHashCode() & int.MaxValue;
}
