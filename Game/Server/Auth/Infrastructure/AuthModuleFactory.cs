using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure.Sqlite;
using GameServer.Auth.Ports;
using GameServer.Auth.Pregame;

namespace GameServer.Auth.Infrastructure;

public sealed record AuthModule(
    AuthConfiguration Configuration,
    AuthApplicationService AuthService,
    SessionManagementService SessionService,
    IPregameEntryGateway PregameEntryGateway,
    IPlayerAccountRepository AccountRepository,
    IVerificationChallengeRepository ChallengeRepository,
    IPlayerSessionRepository SessionRepository,
    ILobbyEntryRepository LobbyEntryRepository);

public static class AuthModuleFactory
{
    public static AuthModule Create(
        AuthConfiguration configuration,
        IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider) =>
        Create(configuration, mailGateway, timeProvider, new AuthDomainEventBus());

    public static AuthModule Create(
        AuthConfiguration configuration,
        IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider,
        AuthDomainEventBus downstreamEventBus)
    {
        AuthRepositoryBundle repositories = new(
            new InMemoryPlayerAccountRepository(),
            new InMemoryVerificationChallengeRepository(),
            new InMemoryPlayerSessionRepository(),
            new InMemoryLobbyEntryRepository());

        return BuildModule(
            new AuthBuildContext(configuration, mailGateway, timeProvider, downstreamEventBus),
            repositories);
    }

    public static AuthModule CreatePersistent(
        AuthConfiguration configuration,
        IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider) =>
        CreatePersistent(configuration, mailGateway, timeProvider, new AuthDomainEventBus());

    public static AuthModule CreatePersistent(
        AuthConfiguration configuration,
        IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider,
        AuthDomainEventBus downstreamEventBus)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        AuthConfiguration validatedConfiguration = configuration.ValidateAuthentication();
        SqliteAuthDatabase database = new(validatedConfiguration.StoragePath);
        AuthRepositoryBundle repositories = new(
            new SqlitePlayerAccountRepository(database),
            new SqliteVerificationChallengeRepository(database),
            new SqlitePlayerSessionRepository(database),
            new SqliteLobbyEntryRepository(database));

        return BuildModule(
            new AuthBuildContext(validatedConfiguration, mailGateway, timeProvider, downstreamEventBus),
            repositories);
    }

    private static AuthModule BuildModule(
        AuthBuildContext context,
        AuthRepositoryBundle repositories)
    {
        ArgumentNullException.ThrowIfNull(context.Configuration);
        ArgumentNullException.ThrowIfNull(context.MailGateway);
        ArgumentNullException.ThrowIfNull(context.TimeProvider);
        ArgumentNullException.ThrowIfNull(context.DownstreamEventBus);

        AuthConfiguration validatedConfiguration = context.Configuration.ValidateAuthentication();
        CryptographicSecretGenerator secretGenerator = new();
        Sha256ContextSecretHasher secretHasher = new();
        Pbkdf2PasswordHasher passwordHasher = new(validatedConfiguration.PasswordHashIterations);

        EnterLobbyCommandHandler enterLobbyHandler = new(
            repositories.SessionRepository,
            repositories.LobbyEntryRepository,
            secretGenerator,
            secretHasher,
            context.DownstreamEventBus,
            validatedConfiguration.SessionTimeToLive);
        EnterLobbyOnAuthPolicy enterLobbyPolicy = new(enterLobbyHandler);

        AuthDomainEventBus authFlowEventBus = context.DownstreamEventBus
            .Subscribe<PlayerAuthenticatedOnRegistrationEvent>(enterLobbyPolicy)
            .Subscribe<PlayerAuthorizedOnLoginEvent>(enterLobbyPolicy);

        VerificationChallengeIssuer challengeIssuer = new(
            repositories.ChallengeRepository,
            context.MailGateway,
            secretGenerator,
            secretHasher,
            context.TimeProvider,
            validatedConfiguration.Verification);
        CreateAccountCommandHandler createAccountHandler = new(
            repositories.AccountRepository,
            passwordHasher,
            challengeIssuer);
        LoginAccountCommandHandler loginAccountHandler = new(
            repositories.AccountRepository,
            passwordHasher,
            authFlowEventBus,
            enterLobbyPolicy,
            context.TimeProvider);
        ConfirmVerificationCodeCommandHandler confirmCodeHandler = new(
            repositories.AccountRepository,
            repositories.ChallengeRepository,
            secretHasher,
            authFlowEventBus,
            enterLobbyPolicy,
            context.TimeProvider,
            validatedConfiguration.Verification);
        SessionManagementService sessionService = new(
            repositories.SessionRepository,
            repositories.LobbyEntryRepository,
            secretHasher,
            context.DownstreamEventBus,
            context.TimeProvider);
        AuthApplicationService authService = new(
            createAccountHandler,
            loginAccountHandler,
            confirmCodeHandler,
            sessionService);
        SessionValidatedPregameEntryGateway pregameEntryGateway = new(sessionService);

        return new AuthModule(
            validatedConfiguration,
            authService,
            sessionService,
            pregameEntryGateway,
            repositories.AccountRepository,
            repositories.ChallengeRepository,
            repositories.SessionRepository,
            repositories.LobbyEntryRepository);
    }

    private sealed record AuthBuildContext(
        AuthConfiguration Configuration,
        IVerificationCodeMailGateway MailGateway,
        TimeProvider TimeProvider,
        AuthDomainEventBus DownstreamEventBus);

    private sealed record AuthRepositoryBundle(
        IPlayerAccountRepository AccountRepository,
        IVerificationChallengeRepository ChallengeRepository,
        IPlayerSessionRepository SessionRepository,
        ILobbyEntryRepository LobbyEntryRepository);
}
