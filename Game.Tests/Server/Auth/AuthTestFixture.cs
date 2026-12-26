using System.Text;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

internal static class AuthTestFixture
{
    internal const string DefaultPassword = "StrongPassword123";
    internal static readonly DateTimeOffset BaseTimestamp = new(2026, 12, 25, 14, 0, 0, TimeSpan.Zero);

    internal static AuthConfiguration CreateFastTestConfiguration() =>
        AuthConfiguration.CreateDefault() with { PasswordHashIterations = PasswordHash.MinimumIterations };

    internal static async Task<AuthenticationCompletedResult> RegisterPlayerAsync(
        TestHarness harness,
        string playerId,
        string email)
    {
        AuthResult<VerificationChallengeIssuedResult> issue = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand(playerId, email, DefaultPassword),
            CancellationToken.None);
        Assert.True(issue.IsSuccess);

        string code = harness.MailGateway.GetLastMessageFor(issue.Value.PlayerId).Code;
        AuthResult<AuthenticationCompletedResult> confirm = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, code));
        Assert.True(confirm.IsSuccess);
        return confirm.Value;
    }

    internal static TestHarness CreateHarness(AuthConfiguration? configuration = null)
    {
        AuthConfiguration activeConfiguration = configuration ?? CreateFastTestConfiguration();
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        RecordingAuthDomainEventHandler<PlayerAuthenticatedOnRegistrationEvent> registrationEvents = new();
        RecordingAuthDomainEventHandler<PlayerAuthorizedOnLoginEvent> loginEvents = new();
        RecordingAuthDomainEventHandler<PlayerEnteredLobbyEvent> lobbyEnteredEvents = new();
        RecordingAuthDomainEventHandler<PlayerSessionRevokedEvent> sessionRevokedEvents = new();

        AuthDomainEventBus downstreamBus = new AuthDomainEventBus()
            .Subscribe(registrationEvents)
            .Subscribe(loginEvents)
            .Subscribe(lobbyEnteredEvents)
            .Subscribe(sessionRevokedEvents);

        AuthModule module = AuthModuleFactory.Create(activeConfiguration, mailGateway, timeProvider, downstreamBus);

        return new TestHarness(
            activeConfiguration,
            timeProvider,
            mailGateway,
            module,
            registrationEvents,
            loginEvents,
            lobbyEnteredEvents,
            sessionRevokedEvents);
    }

    internal sealed record TestHarness(
        AuthConfiguration Configuration,
        FixedTimeProvider TimeProvider,
        InMemoryVerificationCodeMailGateway MailGateway,
        AuthModule Module,
        RecordingAuthDomainEventHandler<PlayerAuthenticatedOnRegistrationEvent> RegistrationEvents,
        RecordingAuthDomainEventHandler<PlayerAuthorizedOnLoginEvent> LoginEvents,
        RecordingAuthDomainEventHandler<PlayerEnteredLobbyEvent> LobbyEnteredEvents,
        RecordingAuthDomainEventHandler<PlayerSessionRevokedEvent> SessionRevokedEvents);
}
