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

public sealed class WorkerPoolMatchCreationPort : IMatchCreationPort, IMatchLauncher, IMatchScopeReader
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public MatchInitialization Initialization { get; } = new(TimeSpan.FromSeconds(3));
    private readonly WorkerPool _workerPool;
    private readonly PrimaryRouter _primaryRouter;
    private readonly MatchRegistry _matchRegistry;
    private readonly DefaultRuleCatalog _ruleCatalog;
    private readonly MatchmakingConfiguration _configuration;
    private readonly AuthDomainEventBus _eventBus;
    private readonly TimeProvider _timeProvider;

    public WorkerPoolMatchCreationPort(
        WorkerPool workerPool,
        PrimaryRouter primaryRouter,
        MatchRegistry matchRegistry,
        DefaultRuleCatalog ruleCatalog,
        MatchmakingConfiguration configuration,
        AuthDomainEventBus eventBus,
        TimeProvider timeProvider)
    {
        _workerPool = workerPool ?? throw new ArgumentNullException(nameof(workerPool));
        _primaryRouter = primaryRouter ?? throw new ArgumentNullException(nameof(primaryRouter));
        _matchRegistry = matchRegistry ?? throw new ArgumentNullException(nameof(matchRegistry));
        _ruleCatalog = ruleCatalog ?? throw new ArgumentNullException(nameof(ruleCatalog));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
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
        MatchCombatParameters parameters = BuildParameters(ruleSet);

        ImmutableArray<MatchParticipant> participants = command.Players
            .Select((player, index) => new MatchParticipant(
                player.PlayerId,
                $"ship-{index + 1}",
                botPlayerIds.Contains(player.PlayerId)))
            .ToImmutableArray();

        ImmutableArray<ShipSpawnSpec> shipSpecs = participants
            .Select((participant, index) => CreateShipSpawnSpec(participant, index, parameters, ruleSet))
            .ToImmutableArray();

        int meteoriteCount = Math.Clamp(
            DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.MeteoriteCountRuleId, _configuration.DefaultMeteoriteCount),
            0,
            16);
        ImmutableArray<MeteoriteSpawnSpec> meteoriteSpecs = BuildMeteorites(meteoriteCount, parameters);

        MatchInitializationPayload initializationPayload = new(
            command.MatchId,
            parameters,
            shipSpecs,
            meteoriteSpecs);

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
            MaxTicks: parameters.MaxTicks);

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

    private MatchCombatParameters BuildParameters(GameRuleSet ruleSet) =>
        new(
            ArenaWidth: Math.Clamp(
                DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ArenaWidthRuleId, _configuration.ArenaWidth),
                600,
                2400),
            ArenaHeight: Math.Clamp(
                DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ArenaHeightRuleId, _configuration.ArenaHeight),
                400,
                1600),
            MaxTicks: Math.Clamp(
                DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.MaxTicksRuleId, _configuration.DefaultMaxTicks),
                60,
                10000),
            ShipMaxSpeed: Math.Clamp(
                DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ShipMaxSpeedRuleId, _configuration.ShipMaxSpeed),
                4,
                40),
            ShipAccelerationStep: _configuration.ShipAccelerationStep,
            ShipTurnRateDegrees: _configuration.ShipTurnRateDegrees,
            ProjectileSpeed: _configuration.ProjectileSpeed,
            ProjectileDamage: Math.Clamp(
                DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ProjectileDamageRuleId, _configuration.ProjectileDamage),
                5,
                100),
            ProjectileLifetimeTicks: _configuration.ProjectileLifetimeTicks,
            FireCooldownTicks: Math.Clamp(
                DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.FireCooldownRuleId, _configuration.FireCooldownTicks),
                1,
                30),
            ShipCollisionRadius: _configuration.ShipCollisionRadius,
            ProjectileCollisionRadius: _configuration.ProjectileCollisionRadius,
            PickupSpawnIntervalTicks: _configuration.PickupSpawnIntervalTicks,
            PickupHealAmount: _configuration.PickupHealAmount);

    private ShipSpawnSpec CreateShipSpawnSpec(
        MatchParticipant participant,
        int participantIndex,
        MatchCombatParameters parameters,
        GameRuleSet ruleSet)
    {
        bool isFirstShip = participantIndex == 0;
        int marginX = Math.Max(120, parameters.ArenaWidth / 6);
        int spawnX = isFirstShip ? marginX : parameters.ArenaWidth - marginX;
        int spawnY = parameters.ArenaHeight / 2;
        int angleDegrees = isFirstShip ? 0 : 180;
        int maxHealth = Math.Clamp(
            DefaultRuleCatalog.ReadIntRule(
                ruleSet,
                DefaultRuleCatalog.ShipHealthRuleId,
                _configuration.ShipMaxHealth),
            20,
            500);
        return new ShipSpawnSpec(
            participant.ShipId,
            participant.PlayerId.Value,
            spawnX,
            spawnY,
            angleDegrees,
            maxHealth,
            parameters.ShipCollisionRadius,
            participant.IsBot);
    }

    private ImmutableArray<MeteoriteSpawnSpec> BuildMeteorites(int count, MatchCombatParameters parameters)
    {
        int centerX = parameters.ArenaWidth / 2;
        int centerY = parameters.ArenaHeight / 2;
        int radiusX = Math.Max(120, parameters.ArenaWidth / 4);
        int radiusY = Math.Max(90, parameters.ArenaHeight / 4);
        return Enumerable.Range(0, count)
            .Select(index =>
            {
                double angleRadians = (2.0 * Math.PI * index / Math.Max(1, count)) + (Math.PI / 4.0);
                int positionX = centerX + (int)Math.Round(Math.Cos(angleRadians) * radiusX * (index % 2 == 0 ? 0.65 : 1.0));
                int positionY = centerY + (int)Math.Round(Math.Sin(angleRadians) * radiusY);
                return new MeteoriteSpawnSpec(
                    $"meteorite-{index + 1}",
                    positionX,
                    positionY,
                    _configuration.MeteoriteCollisionRadius);
            })
            .ToImmutableArray();
    }
}
