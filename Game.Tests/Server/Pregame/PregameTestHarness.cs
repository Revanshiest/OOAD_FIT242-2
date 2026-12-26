using Game.Tests.Server.Auth;
using Game.Tests.Server.Resharding;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Endpoint;
using GameServer.Messaging;
using GameServer.Pregame;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Scaling;
using GameServer.Workers;

namespace Game.Tests.Server.Pregame;

public sealed class PregameTestHarness : IDisposable
{
    public PregameTestHarness(MatchmakingConfiguration? customConfiguration = null, MatchMode? mode = null)
    {
        TimeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        MailGateway = new InMemoryVerificationCodeMailGateway();
        EventBus = new AuthDomainEventBus();
        Configuration = customConfiguration ?? MatchmakingConfiguration.CreateDefault();

        AuthConfiguration authConfiguration = new AuthConfiguration
        {
            PasswordHashIterations = 10000
        }.Validate();
        AuthModule = AuthModuleFactory.Create(authConfiguration, MailGateway, TimeProvider, EventBus);

        CommandDeserializer = new JsonServerCommandDeserializer(TimeProvider);
        GameWorkerSettings workerSettings = GameWorkerSettings.CreateDefault();
        ReshardingTable reshardingTable = new(1);
        SnapshotStore = new InMemorySnapshotStore();
        WorkerPool = new WorkerPool(
            workerSettings,
            TimeProvider,
            new NullGameTerminationObserver(),
            CommandDeserializer,
            new DefaultGameFactory(),
            new JsonServerSnapshotCodec(),
            new RecordingOverflowSink(),
            SnapshotStore);
        PrimaryRouter = new PrimaryRouter(
            [new BoundedMessageQueue<InboundMessage>(16)],
            reshardingTable);
        WorkerPool.AttachRouter(PrimaryRouter);
        WorkerId = WorkerPool.StartWorker();

        RuleCatalog = new DefaultRuleCatalog(EventBus, TimeProvider);
        MatchRegistry = new MatchRegistry();
        mode ??= MatchMode.Duel();
        LaunchPolicy = mode.Selection;
        BotController = mode.Bots;
        MatchCreationPort = new WorkerMatchLauncher(
            WorkerPool,
            PrimaryRouter,
            MatchRegistry,
            RuleCatalog,
            Configuration,
            EventBus,
            TimeProvider, mode);
        ReservedMatchLauncher launcher = new(MatchCreationPort, MatchRegistry, EventBus, TimeProvider);
        MatchmakingPool = new MatchmakingPool(
            LaunchPolicy,
            launcher,
            MatchRegistry,
            RuleCatalog,
            Configuration,
            EventBus,
            TimeProvider, mode.Training);
        LobbyService = new PrivateLobbyService(
            MatchmakingPool,
            launcher,
            RuleCatalog,
            Configuration,
            EventBus,
            TimeProvider);
        TickCoordinator = new MatchTickCoordinator(
            MatchRegistry,
            MatchmakingPool,
            MatchCreationPort,
            PrimaryRouter,
            BotController,
            Configuration,
            TimeProvider);

        CombatCommandRegistrar.Register(
            CommandDeserializer,
            Configuration,
            TickCoordinator.HandleMatchCompleted, MatchCreationPort.Initialization, mode.Combat);

        SessionAuthenticator = new SessionTokenAuthenticator(AuthModule.SessionService);
        OwnershipRule = new GameItemOwnershipAdmissionRule(MatchCreationPort.TryGetGameScopeById, CommandDeserializer.Permissions);
        Endpoint = new Endpoint(
            SessionAuthenticator,
            new InboundMessageParser(),
            PrimaryRouter,
            new PermissiveRateLimiter(),
            TimeProvider,
            [OwnershipRule.Evaluate]);

        PregameHttpHandler = new PregameHttpRouteHandler(
            AuthModule.PregameEntryGateway,
            MatchmakingPool,
            LobbyService,
            RuleCatalog,
            MatchRegistry,
            MatchCreationPort,
            WorkerPool,
            PrimaryRouter,
            TimeProvider);
        AuthHttpHandler = new AuthHttpRouteHandler(AuthModule.AuthService);
        CompositeHttpHandler = new HttpRouteTable([AuthHttpHandler, PregameHttpHandler]);
    }

    public FixedTimeProvider TimeProvider { get; }

    public InMemoryVerificationCodeMailGateway MailGateway { get; }

    public AuthDomainEventBus EventBus { get; }

    public MatchmakingConfiguration Configuration { get; }

    public AuthModule AuthModule { get; }

    public JsonServerCommandDeserializer CommandDeserializer { get; }

    public InMemorySnapshotStore SnapshotStore { get; }

    public WorkerPool WorkerPool { get; }

    public PrimaryRouter PrimaryRouter { get; }

    public int WorkerId { get; }

    public DefaultRuleCatalog RuleCatalog { get; }

    public MatchRegistry MatchRegistry { get; }

    public IMatchLaunchRulePolicy LaunchPolicy { get; }

    public IBotController BotController { get; }

    public WorkerMatchLauncher MatchCreationPort { get; }

    public MatchmakingPool MatchmakingPool { get; }

    public PrivateLobbyService LobbyService { get; }

    public MatchTickCoordinator TickCoordinator { get; }

    public SessionTokenAuthenticator SessionAuthenticator { get; }

    public GameItemOwnershipAdmissionRule OwnershipRule { get; }

    public Endpoint Endpoint { get; }

    public PregameHttpRouteHandler PregameHttpHandler { get; }

    public AuthHttpRouteHandler AuthHttpHandler { get; }

    public HttpRouteTable CompositeHttpHandler { get; }

    public async Task<(AuthenticatedPlayerContext Context, string AccessToken)> RegisterAndAuthenticateAsync(
        string playerId,
        string email,
        string password = "StrongPassword123!")
    {
        AuthResult<VerificationChallengeIssuedResult> registerResult = await AuthModule.AuthService
            .CreateAccountAsync(new CreateAccountCommand(playerId, email, password), CancellationToken.None);
        VerificationChallengeIssuedResult issued = registerResult.Match(
            value => value,
            failure => throw new InvalidOperationException($"Registration failed: {failure.ErrorCode} {failure.Message}"));

        string code = MailGateway.SentMessages
            .Last(message => string.Equals(message.RecipientEmail.Value, email, StringComparison.OrdinalIgnoreCase))
            .Code;

        AuthenticationCompletedResult completed = AuthModule.AuthService
            .ConfirmVerificationCode(new ConfirmVerificationCodeCommand(issued.ChallengeId, code))
            .Match(
                value => value,
                failure => throw new InvalidOperationException($"Verification failed: {failure.ErrorCode} {failure.Message}"));

        AuthenticatedPlayerContext context = new(
            completed.Session.PlayerId,
            completed.Session.SessionId,
            completed.Session.ExpiresAtUtc);
        return (context, completed.Session.AccessToken);
    }

    public static AuthenticatedPlayerContext CreatePlayerContext(string playerId) =>
        new(
            PlayerId.Parse(playerId),
            SessionId.New(),
            new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        TickCoordinator.Dispose();
        WorkerPool.StopAll();
    }
}
