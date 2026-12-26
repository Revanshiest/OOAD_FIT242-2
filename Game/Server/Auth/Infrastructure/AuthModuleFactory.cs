using GameServer.Auth.Application;
using GameServer.Auth.Domain;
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
    ILobbyEntryRepository LobbyEntryRepository,
    SessionAdmission Admission);

public sealed record AuthenticationDependencies(
    ISecureSecretGenerator Secrets,
    ISecretHasher Hasher,
    IPasswordHasher Passwords)
{
    public static AuthenticationDependencies Defaults(AuthConfiguration settings) =>
        new(new CryptographicSecretGenerator(), new Sha256ContextSecretHasher(),
            new Pbkdf2PasswordHasher(settings.PasswordHashIterations));
}

public sealed record AuthProfile(AuthConfiguration Settings, AuthStorage Storage,
    IVerificationDelivery Delivery, TimeProvider Clock, IAuthDomainEventPublisher Events)
{
    public AuthProfile(AuthConfiguration settings, AuthStorage storage, IVerificationCodeMailGateway mail,
        TimeProvider clock, IAuthDomainEventPublisher events)
        : this(settings, storage, new EmailVerificationDelivery(storage.Challenges, mail), clock, events)
    {
    }

    public AuthenticationDependencies Dependencies { get; init; } = AuthenticationDependencies.Defaults(Settings);
    public IIdentityVerification<LoginAccountCommand>? Login { get; init; }
    public IIdentityVerification<ConfirmVerificationCodeCommand>? Confirmation { get; init; }
}

public static class AuthModuleFactory
{
    public static AuthModule Create(AuthConfiguration configuration, IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider, AuthDomainEventBus? downstreamEventBus = null) =>
        Build(new AuthProfile(configuration, AuthStorage.InMemory(), mailGateway, timeProvider,
            downstreamEventBus ?? new AuthDomainEventBus()));

    public static AuthModule CreatePersistent(AuthConfiguration configuration, IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider, AuthDomainEventBus? downstreamEventBus = null) =>
        Build(new AuthProfile(configuration, AuthStorage.Persistent(configuration.StoragePath), mailGateway,
            timeProvider, downstreamEventBus ?? new AuthDomainEventBus()));

    public static AuthModule Build(AuthProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var settings = profile.Settings.ValidateAuthentication();
        var storage = profile.Storage;
        var dependencies = profile.Dependencies;
        var enterLobby = new EnterLobbyCommandHandler(storage.Sessions, storage.Lobby,
            dependencies.Secrets, dependencies.Hasher, settings.SessionTimeToLive);
        var admission = new SessionAdmission(storage.Transactions, enterLobby.Handle, profile.Events);
        var issuer = new VerificationChallengeIssuer(storage.Challenges, new VerificationDeliveryBoundary(profile.Delivery),
            dependencies.Secrets, dependencies.Hasher, profile.Clock, settings.Verification, storage.Transactions);
        var registration = new CreateAccountCommandHandler(storage.Accounts, dependencies.Passwords, issuer);
        var login = profile.Login ?? new LoginAccountCommandHandler(storage.Accounts, dependencies.Passwords, profile.Clock);
        var confirmation = profile.Confirmation ?? new ConfirmVerificationCodeCommandHandler(storage.Accounts,
            storage.Challenges, dependencies.Hasher, profile.Clock, settings.Verification);
        var sessions = new SessionManagementService(storage.Sessions, storage.Lobby,
            dependencies.Hasher, profile.Events, profile.Clock, storage.Transactions);
        var service = new AuthApplicationService(registration, login, admission, confirmation, sessions);
        return new AuthModule(settings, service, sessions, new SessionValidatedPregameEntryGateway(sessions),
            storage.Accounts, storage.Challenges, storage.Sessions, storage.Lobby, admission);
    }
}
