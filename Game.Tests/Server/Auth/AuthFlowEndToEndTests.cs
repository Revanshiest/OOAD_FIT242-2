using System.Text;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

public class AuthFlowEndToEndTests
{
    private const string DefaultPassword = "StrongPassword123";
    private static readonly DateTimeOffset BaseTimestamp = new(2026, 12, 25, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RegistrationFlow_CreatesAccountPublishesEventsAndIssuesLobbySession()
    {
        TestHarness harness = CreateHarness();

        AuthResult<VerificationChallengeIssuedResult> issueResult = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("  Hero_One ", " HERO@EXAMPLE.COM ", DefaultPassword),
            CancellationToken.None);

        Assert.True(issueResult.IsSuccess);
        Assert.Equal("hero_one", issueResult.Value.PlayerId.Value);
        Assert.Equal(AuthFlowType.Registration, issueResult.Value.FlowType);

        VerificationCodeEmailMessage sentEmail = harness.MailGateway.GetLastMessageFor(issueResult.Value.PlayerId);
        Assert.Equal("hero@example.com", sentEmail.RecipientEmail.Value);

        VerificationChallenge storedChallenge = harness.Module.ChallengeRepository.FindById(issueResult.Value.ChallengeId).Match(
            challenge => challenge,
            () => throw new InvalidOperationException("Challenge was not stored."));
        Assert.DoesNotContain(
            Encoding.UTF8.GetBytes(sentEmail.Code),
            storedChallenge.CodeHash.AsSpan().ToArray());
        Assert.DoesNotContain(
            Encoding.UTF8.GetBytes(DefaultPassword),
            storedChallenge.PendingPasswordHash.Hash.AsSpan().ToArray());

        AuthResult<AuthenticationCompletedResult> confirmResult = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issueResult.Value.ChallengeId, sentEmail.Code));

        Assert.True(confirmResult.IsSuccess);
        Assert.Equal("hero_one", confirmResult.Value.Session.PlayerId.Value);
        Assert.Equal(confirmResult.Value.Session.SessionId, confirmResult.Value.LobbyEntry.SessionId);
        Assert.Equal(BaseTimestamp, confirmResult.Value.Session.IssuedAtUtc);
        Assert.Equal(BaseTimestamp + harness.Configuration.SessionTimeToLive, confirmResult.Value.Session.ExpiresAtUtc);
        Assert.True(harness.Module.AccountRepository.ExistsByPlayerId(PlayerId.Parse("hero_one")));
        Assert.True(harness.Module.AccountRepository.ExistsByEmail(EmailAddress.Parse("hero@example.com")));
        Assert.Single(harness.RegistrationEvents.Events);
        Assert.Empty(harness.LoginEvents.Events);
        Assert.Single(harness.LobbyEnteredEvents.Events);
        Assert.Equal("hero_one", harness.LobbyEnteredEvents.Events[0].LobbyEntry.PlayerId.Value);
    }

    [Theory]
    [InlineData("PLAYER_ALPHA")]
    [InlineData("  ALPHA@EXAMPLE.COM  ")]
    public async Task LoginFlow_AcceptsPlayerIdOrEmailWithValidPasswordWithoutSendingEmail(string rawIdentifier)
    {
        TestHarness harness = CreateHarness();
        _ = await RegisterPlayerAsync(harness, "player_alpha", "alpha@example.com");
        int mailCountAfterRegistration = harness.MailGateway.SentMessages.Count;

        AuthResult<AuthenticationCompletedResult> loginResult = harness.Module.AuthService.LoginAccount(
            new LoginAccountCommand(rawIdentifier, DefaultPassword));

        Assert.True(loginResult.IsSuccess);
        Assert.Equal(AuthFlowType.Login, loginResult.Value.FlowType);
        Assert.Equal("player_alpha", loginResult.Value.Session.PlayerId.Value);
        Assert.Equal(mailCountAfterRegistration, harness.MailGateway.SentMessages.Count);
        Assert.Single(harness.RegistrationEvents.Events);
        Assert.Single(harness.LoginEvents.Events);
        Assert.Equal(2, harness.LobbyEnteredEvents.Events.Count);
    }

    [Fact]
    public async Task LoginFlow_RejectsUnknownUserAndWrongPasswordWithUniformError()
    {
        TestHarness harness = CreateHarness();
        _ = await RegisterPlayerAsync(harness, "player_secure", "secure@example.com");

        AuthResult<AuthenticationCompletedResult> unknownNick = harness.Module.AuthService.LoginAccount(
            new LoginAccountCommand("unknown_player", DefaultPassword));
        AuthResult<AuthenticationCompletedResult> unknownEmail = harness.Module.AuthService.LoginAccount(
            new LoginAccountCommand("missing@example.com", DefaultPassword));
        AuthResult<AuthenticationCompletedResult> wrongPassword = harness.Module.AuthService.LoginAccount(
            new LoginAccountCommand("player_secure", "WrongPassword123"));

        Assert.Equal(AuthErrorCode.InvalidCredentials, unknownNick.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidCredentials, unknownEmail.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidCredentials, wrongPassword.Failure.ErrorCode);
        Assert.Equal(unknownNick.Failure.Message, wrongPassword.Failure.Message);
    }

    [Fact]
    public async Task RegistrationFlow_RejectsInvalidPasswordDuplicatePlayerIdAndDuplicateEmail()
    {
        TestHarness harness = CreateHarness();
        AuthResult<VerificationChallengeIssuedResult> weakPassword = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("weak_user", "weak@example.com", "short"),
            CancellationToken.None);
        Assert.Equal(AuthErrorCode.InvalidPassword, weakPassword.Failure.ErrorCode);

        _ = await RegisterPlayerAsync(harness, "player_one", "one@example.com");
        harness.TimeProvider.Advance(harness.Configuration.ResendCooldown);

        AuthResult<VerificationChallengeIssuedResult> duplicatePlayerId = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("player_one", "two@example.com", DefaultPassword),
            CancellationToken.None);
        AuthResult<VerificationChallengeIssuedResult> duplicateEmail = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("player_two", "one@example.com", DefaultPassword),
            CancellationToken.None);

        Assert.Equal(AuthErrorCode.PlayerIdAlreadyExists, duplicatePlayerId.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.EmailAlreadyExists, duplicateEmail.Failure.ErrorCode);
    }

    [Fact]
    public async Task ConfirmVerificationCode_AcceptsAtExactTtlAndRejectsOneMillisecondPastTtl()
    {
        TestHarness exactBoundaryHarness = CreateHarness();
        AuthResult<VerificationChallengeIssuedResult> exactIssue = await exactBoundaryHarness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("boundary_ok", "ok@example.com", DefaultPassword),
            CancellationToken.None);
        string exactCode = exactBoundaryHarness.MailGateway.GetLastMessageFor(exactIssue.Value.PlayerId).Code;
        exactBoundaryHarness.TimeProvider.Advance(exactBoundaryHarness.Configuration.VerificationCodeTimeToLive);

        AuthResult<AuthenticationCompletedResult> exactResult = exactBoundaryHarness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(exactIssue.Value.ChallengeId, exactCode));
        Assert.True(exactResult.IsSuccess);

        TestHarness expiredHarness = CreateHarness();
        AuthResult<VerificationChallengeIssuedResult> expiredIssue = await expiredHarness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("boundary_exp", "exp@example.com", DefaultPassword),
            CancellationToken.None);
        string expiredCode = expiredHarness.MailGateway.GetLastMessageFor(expiredIssue.Value.PlayerId).Code;
        expiredHarness.TimeProvider.Advance(
            expiredHarness.Configuration.VerificationCodeTimeToLive + TimeSpan.FromMilliseconds(1));

        AuthResult<AuthenticationCompletedResult> expiredResult = expiredHarness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(expiredIssue.Value.ChallengeId, expiredCode));
        Assert.Equal(AuthErrorCode.ChallengeExpired, expiredResult.Failure.ErrorCode);

        AuthResult<AuthenticationCompletedResult> retryAfterExpiry = expiredHarness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(expiredIssue.Value.ChallengeId, expiredCode));
        Assert.Equal(AuthErrorCode.ChallengeExpired, retryAfterExpiry.Failure.ErrorCode);
    }

    [Fact]
    public async Task ConfirmVerificationCode_RejectsReuseOfAlreadyConfirmedCode()
    {
        TestHarness harness = CreateHarness();
        AuthResult<VerificationChallengeIssuedResult> issue = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("reuse_player", "reuse@example.com", DefaultPassword),
            CancellationToken.None);
        string code = harness.MailGateway.GetLastMessageFor(issue.Value.PlayerId).Code;

        AuthResult<AuthenticationCompletedResult> first = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, code));
        AuthResult<AuthenticationCompletedResult> second = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, code));

        Assert.True(first.IsSuccess);
        Assert.Equal(AuthErrorCode.ChallengeAlreadyUsed, second.Failure.ErrorCode);
    }

    [Fact]
    public async Task ConfirmVerificationCode_InvalidatesChallengeAfterMaximumFailedAttempts()
    {
        AuthConfiguration configuration = CreateFastTestConfiguration() with { MaximumVerificationAttempts = 3 };
        TestHarness harness = CreateHarness(configuration);
        AuthResult<VerificationChallengeIssuedResult> issue = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("attempts_player", "attempts@example.com", DefaultPassword),
            CancellationToken.None);
        string validCode = harness.MailGateway.GetLastMessageFor(issue.Value.PlayerId).Code;
        string wrongCode = validCode == "000000" ? "111111" : "000000";

        AuthResult<AuthenticationCompletedResult> attemptOne = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, wrongCode));
        AuthResult<AuthenticationCompletedResult> attemptTwo = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, wrongCode));
        AuthResult<AuthenticationCompletedResult> attemptThree = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, wrongCode));
        AuthResult<AuthenticationCompletedResult> attemptWithValidCode = harness.Module.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, validCode));

        Assert.Equal(AuthErrorCode.InvalidVerificationCode, attemptOne.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidVerificationCode, attemptTwo.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeAttemptsExhausted, attemptThree.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeAttemptsExhausted, attemptWithValidCode.Failure.ErrorCode);
        Assert.DoesNotContain(validCode, attemptOne.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAccount_EnforcesResendCooldownByPlayerIdAndEmail()
    {
        TestHarness harness = CreateHarness();
        AuthResult<VerificationChallengeIssuedResult> initial = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("cooldown_player", "cooldown@example.com", DefaultPassword),
            CancellationToken.None);
        Assert.True(initial.IsSuccess);

        harness.TimeProvider.Advance(harness.Configuration.ResendCooldown - TimeSpan.FromMilliseconds(1));

        AuthResult<VerificationChallengeIssuedResult> tooSoonSamePlayer = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("cooldown_player", "other@example.com", DefaultPassword),
            CancellationToken.None);
        AuthResult<VerificationChallengeIssuedResult> tooSoonSameEmail = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("other_player", "cooldown@example.com", DefaultPassword),
            CancellationToken.None);

        Assert.Equal(AuthErrorCode.ResendCooldownActive, tooSoonSamePlayer.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ResendCooldownActive, tooSoonSameEmail.Failure.ErrorCode);

        harness.TimeProvider.Advance(TimeSpan.FromMilliseconds(1));

        AuthResult<VerificationChallengeIssuedResult> allowedAtBoundary = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("cooldown_player", "cooldown@example.com", DefaultPassword),
            CancellationToken.None);
        Assert.True(allowedAtBoundary.IsSuccess);
    }

    [Fact]
    public async Task CreateAccount_ReturnsStructuredErrorWithoutPersistingChallengeOnMailFailure()
    {
        TestHarness harness = CreateHarness();
        harness.MailGateway.ConfigureNextResult(
            AuthResult<AuthUnit>.Fail(AuthErrorCode.MailDeliveryTimedOut, "Verification email delivery timed out."));

        AuthResult<VerificationChallengeIssuedResult> failed = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("mail_fail_user", "mailfail@example.com", DefaultPassword),
            CancellationToken.None);

        Assert.Equal(AuthErrorCode.MailDeliveryTimedOut, failed.Failure.ErrorCode);
        Assert.False(harness.Module.AccountRepository.ExistsByPlayerId(PlayerId.Parse("mail_fail_user")));

        harness.MailGateway.ConfigureNextResult(AuthResult<AuthUnit>.Success(new AuthUnit()));
        AuthResult<VerificationChallengeIssuedResult> retry = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("mail_fail_user", "mailfail@example.com", DefaultPassword),
            CancellationToken.None);
        Assert.True(retry.IsSuccess);
    }

    [Fact]
    public async Task ConfirmVerificationCode_AllowsOnlyOneWinnerUnderConcurrency()
    {
        TestHarness harness = CreateHarness();
        AuthResult<VerificationChallengeIssuedResult> issue = await harness.Module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("race_player", "race@example.com", DefaultPassword),
            CancellationToken.None);
        string code = harness.MailGateway.GetLastMessageFor(issue.Value.PlayerId).Code;

        Task<AuthResult<AuthenticationCompletedResult>>[] attempts = Enumerable
            .Range(0, 8)
            .Select(_ => Task.Run(() => harness.Module.AuthService.ConfirmVerificationCode(
                new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, code))))
            .ToArray();

        AuthResult<AuthenticationCompletedResult>[] results = await Task.WhenAll(attempts);

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.Equal(7, results.Count(result => result.IsFailure && result.Failure.ErrorCode == AuthErrorCode.ChallengeAlreadyUsed));
    }

    [Fact]
    public async Task SessionLifecycle_ValidatesTtlBoundaryAndRevocation()
    {
        TestHarness harness = CreateHarness();
        AuthenticationCompletedResult completed = await RegisterPlayerAsync(harness, "session_user", "session@example.com");
        string token = completed.Session.AccessToken;

        PlayerSession storedSession = harness.Module.SessionRepository.FindBySessionId(completed.Session.SessionId).Match(
            session => session,
            () => throw new InvalidOperationException("Session was not stored."));
        Assert.DoesNotContain(
            Encoding.UTF8.GetBytes(token),
            storedSession.TokenHash.AsSpan().ToArray());

        Assert.True(harness.Module.AuthService.GetLobbyStatus(token).IsSuccess);
        harness.TimeProvider.Advance(harness.Configuration.SessionTimeToLive);
        Assert.True(harness.Module.AuthService.ValidateSession(new ValidateSessionCommand(token)).IsSuccess);

        harness.TimeProvider.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(
            AuthErrorCode.SessionExpired,
            harness.Module.AuthService.ValidateSession(new ValidateSessionCommand(token)).Failure.ErrorCode);

        TestHarness revokeHarness = CreateHarness();
        AuthenticationCompletedResult revocable = await RegisterPlayerAsync(revokeHarness, "revoke_user", "revoke@example.com");
        AuthResult<AuthUnit> revokeResult = revokeHarness.Module.AuthService.RevokeSession(
            new RevokeSessionCommand(revocable.Session.AccessToken));

        Assert.True(revokeResult.IsSuccess);
        Assert.Single(revokeHarness.SessionRevokedEvents.Events);
        Assert.Equal(
            AuthErrorCode.SessionRevoked,
            revokeHarness.Module.AuthService.ValidateSession(new ValidateSessionCommand(revocable.Session.AccessToken)).Failure.ErrorCode);
        Assert.True(revokeHarness.Module.LobbyEntryRepository.FindBySessionId(revocable.Session.SessionId).IsNone);
    }

    private static AuthConfiguration CreateFastTestConfiguration() =>
        AuthConfiguration.CreateDefault() with { PasswordHashIterations = PasswordHash.MinimumIterations };

    private static async Task<AuthenticationCompletedResult> RegisterPlayerAsync(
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

    private static TestHarness CreateHarness(AuthConfiguration? configuration = null)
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

    private sealed record TestHarness(
        AuthConfiguration Configuration,
        FixedTimeProvider TimeProvider,
        InMemoryVerificationCodeMailGateway MailGateway,
        AuthModule Module,
        RecordingAuthDomainEventHandler<PlayerAuthenticatedOnRegistrationEvent> RegistrationEvents,
        RecordingAuthDomainEventHandler<PlayerAuthorizedOnLoginEvent> LoginEvents,
        RecordingAuthDomainEventHandler<PlayerEnteredLobbyEvent> LobbyEnteredEvents,
        RecordingAuthDomainEventHandler<PlayerSessionRevokedEvent> SessionRevokedEvents);
}
