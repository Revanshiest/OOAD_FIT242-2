using Game.IoC;
using GameServer.Auth.Application;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Endpoint;
using GameServer.Pregame;
using GameServer.Routing;
using GameServer.Scaling;
using GameServer.Workers;

namespace GameServer.IoC;

public sealed class RegisterIoCDependencyPregame : ICommand
{
    public const string FailureHandlerKey = "Server.Pregame.FailureHandler";
    public const string LauncherKey = "Server.Pregame.Launcher";
    public const string ScopeReaderKey = "Server.Pregame.Scopes";
    public const string ModeKey = "Server.Pregame.Mode";
    public const string ConfigurationKey = "Server.Matchmaking.Configuration";
    public const string PoolKey = "Server.Matchmaking.Pool";
    public const string LaunchPolicyKey = "Server.Matchmaking.LaunchPolicy";

    public const string RuleCatalogKey = "Server.Pregame.RuleCatalog";
    public const string RuleApprovalPortKey = "Server.Pregame.RuleApprovalPort";
    public const string RuleReadModelQueryKey = "Server.Pregame.RuleReadModelQuery";
    public const string MatchRegistryKey = "Server.Pregame.MatchRegistry";
    public const string MatchCreationPortKey = "Server.Pregame.MatchCreationPort";
    public const string PrivateLobbyServiceKey = "Server.Pregame.PrivateLobbyService";
    public const string TickCoordinatorKey = "Server.Pregame.TickCoordinator";
    public const string BotControllerKey = "Server.Pregame.BotController";
    public const string HttpHandlerKey = "Server.Pregame.HttpHandler";

    private readonly RuleBook _book;
    private readonly IPregameEntryGateway _entryGateway;
    private readonly WorkerPool _workerPool;
    private readonly PrimaryRouter _primaryRouter;
    private readonly JsonServerCommandDeserializer _commandDeserializer;
    private readonly MatchmakingConfiguration _configuration;
    private readonly AuthDomainEventBus _eventBus;
    private readonly TimeProvider _timeProvider;

    public RegisterIoCDependencyPregame(
        IPregameEntryGateway entryGateway,
        WorkerPool workerPool,
        PrimaryRouter primaryRouter,
        JsonServerCommandDeserializer commandDeserializer,
        MatchmakingConfiguration configuration,
        AuthDomainEventBus eventBus,
        TimeProvider timeProvider, RuleBook? book = null)
    {
        _book = book ?? DuelBalance.Create(configuration);
        _entryGateway = entryGateway ?? throw new ArgumentNullException(nameof(entryGateway));
        _workerPool = workerPool ?? throw new ArgumentNullException(nameof(workerPool));
        _primaryRouter = primaryRouter ?? throw new ArgumentNullException(nameof(primaryRouter));
        _commandDeserializer = commandDeserializer ?? throw new ArgumentNullException(nameof(commandDeserializer));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public void Execute()
    {
        DefaultRuleCatalog ruleCatalog = new(_eventBus, _timeProvider, _book);
        MatchRegistry matchRegistry = new();
        var mode = ResolveOrDefault(ModeKey, MatchMode.Duel);
        var launchPolicy = ResolveOrDefault(LaunchPolicyKey, () => mode.Selection);
        var botController = ResolveOrDefault(BotControllerKey, () => mode.Bots);
        WorkerMatchLauncher matchCreationPort = new(
            _workerPool,
            _primaryRouter,
            matchRegistry,
            ruleCatalog,
            _configuration,
            _eventBus,
            _timeProvider, mode);
        var provider = ResolveOrDefault<IMatchLauncher>(LauncherKey, () => matchCreationPort);
        var scopes = ResolveOrDefault<IMatchScopeReader>(ScopeReaderKey, () => matchCreationPort);
        ReservedMatchLauncher launcher = new(provider, matchRegistry, _eventBus, _timeProvider);
        MatchmakingPool matchmakingPool = new(
            launchPolicy,
            launcher,
            matchRegistry,
            ruleCatalog,
            _configuration,
            _eventBus,
            _timeProvider, mode.Training);
        PrivateLobbyService lobbyService = new(
            matchmakingPool,
            launcher,
            ruleCatalog,
            _configuration,
            _eventBus,
            _timeProvider);
        MatchTickCoordinator tickCoordinator = new(
            matchRegistry,
            matchmakingPool,
            scopes,
            _primaryRouter,
            botController,
            _configuration,
            _timeProvider, ResolveOrDefault<ICommandFailureHandler>(FailureHandlerKey, () => new CommandFailureDispatcher()));

        CombatCommandRegistrar.Register(
            _commandDeserializer,
            _configuration,
            tickCoordinator.HandleMatchCompleted, matchCreationPort.Initialization, mode.Combat);

        PregameHttpRouteHandler httpHandler = new(
            _entryGateway,
            matchmakingPool,
            lobbyService,
            ruleCatalog,
            matchRegistry,
            scopes,
            _workerPool,
            _primaryRouter,
            _timeProvider);

        RegisterScopedInstance(ConfigurationKey, _configuration);
        RegisterScopedInstance(PoolKey, matchmakingPool);
        RegisterScopedInstance(RuleCatalogKey, ruleCatalog);
        RegisterScopedInstance<IRuleApprovalPort>(RuleApprovalPortKey, ruleCatalog);
        RegisterScopedInstance<IPregameRuleSelectionReadModelQuery>(RuleReadModelQueryKey, ruleCatalog);
        RegisterScopedInstance(MatchRegistryKey, matchRegistry);
        RegisterScopedInstance(MatchCreationPortKey, matchCreationPort);
        RegisterScopedInstance(PrivateLobbyServiceKey, lobbyService);
        RegisterScopedInstance(TickCoordinatorKey, tickCoordinator);
        RegisterScopedInstance(HttpHandlerKey, httpHandler);
    }

    private static T ResolveOrDefault<T>(string key, Func<T> create) where T : class
    {
        var existing = OptionalIocDependency.Resolve<T>(key);
        if (existing is not null) return existing;
        var instance = create();
        RegisterScopedInstance(key, instance);
        return instance;
    }

    private static void RegisterScopedInstance<TDependency>(string key, TDependency instance)
        where TDependency : notnull =>
        Ioc.Resolve<ICommand>("IoC.Register", key, (object[] _) => instance).Execute();
}
