using System.Text;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Infrastructure.Sqlite;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

public sealed class SqliteAuthPersistenceTests : IDisposable
{
    private const string DefaultPassword = "StrongPassword123";
    private static readonly DateTimeOffset BaseTimestamp = new(2026, 12, 25, 21, 0, 0, TimeSpan.Zero);

    private readonly string _tempDirectoryPath = Path.Combine(
        Path.GetTempPath(),
        $"game-auth-sqlite-tests-{Guid.NewGuid():N}");

    private string StorageFilePath => Path.Combine(_tempDirectoryPath, "auth-state.db");

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectoryPath))
        {
            Directory.Delete(_tempDirectoryPath, recursive: true);
        }
    }

    [Fact]
    public async Task CreatePersistent_PersistsAccountsSessionsAndLobbyEntriesInSqliteAcrossRestart()
    {
        AuthConfiguration configuration = CreateTestConfiguration();
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule initialModule = AuthModuleFactory.CreatePersistent(configuration, mailGateway, timeProvider);

        AuthResult<VerificationChallengeIssuedResult> issueResult = await initialModule.AuthService.CreateAccountAsync(
            new CreateAccountCommand("sqlite_player", "sqlite@example.com", DefaultPassword),
            CancellationToken.None);
        Assert.True(issueResult.IsSuccess);

        string otpCode = mailGateway.GetLastMessageFor(issueResult.Value.PlayerId).Code;
        AuthResult<AuthenticationCompletedResult> confirmResult = initialModule.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issueResult.Value.ChallengeId, otpCode));
        Assert.True(confirmResult.IsSuccess);

        string accessToken = confirmResult.Value.Session.AccessToken;
        byte[] rawDatabaseBytes = File.ReadAllBytes(StorageFilePath);
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(DefaultPassword), rawDatabaseBytes);
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(accessToken), rawDatabaseBytes);

        AuthModule reloadedModule = AuthModuleFactory.CreatePersistent(configuration, mailGateway, timeProvider);

        Assert.True(reloadedModule.AccountRepository.ExistsByPlayerId(PlayerId.Parse("sqlite_player")));
        Assert.True(reloadedModule.AccountRepository.ExistsByEmail(EmailAddress.Parse("sqlite@example.com")));
        Assert.True(reloadedModule.AuthService.GetLobbyStatus(accessToken).IsSuccess);

        AuthResult<AuthenticationCompletedResult> loginByNick = reloadedModule.AuthService.LoginAccount(
            new LoginAccountCommand("sqlite_player", DefaultPassword));
        AuthResult<AuthenticationCompletedResult> loginByEmail = reloadedModule.AuthService.LoginAccount(
            new LoginAccountCommand("sqlite@example.com", DefaultPassword));

        Assert.True(loginByNick.IsSuccess);
        Assert.True(loginByEmail.IsSuccess);

        AuthResult<AuthUnit> revokeResult = reloadedModule.AuthService.RevokeSession(
            new RevokeSessionCommand(accessToken));
        Assert.True(revokeResult.IsSuccess);

        AuthModule afterRevokeModule = AuthModuleFactory.CreatePersistent(configuration, mailGateway, timeProvider);
        Assert.Equal(
            AuthErrorCode.SessionRevoked,
            afterRevokeModule.AuthService.ValidateSession(new ValidateSessionCommand(accessToken)).Failure.ErrorCode);
        Assert.True(afterRevokeModule.LobbyEntryRepository.FindBySessionId(confirmResult.Value.Session.SessionId).IsNone);
    }

    [Fact]
    public async Task SqliteRepositories_EnforceUniqueConstraintsAndConditionalUpdates()
    {
        AuthConfiguration configuration = CreateTestConfiguration();
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule initialModule = AuthModuleFactory.CreatePersistent(configuration, mailGateway, timeProvider);

        AuthResult<VerificationChallengeIssuedResult> issue = await initialModule.AuthService.CreateAccountAsync(
            new CreateAccountCommand("dup_user", "dup@example.com", DefaultPassword),
            CancellationToken.None);
        string code = mailGateway.GetLastMessageFor(issue.Value.PlayerId).Code;
        VerificationChallenge staleChallenge = initialModule.ChallengeRepository
            .FindById(issue.Value.ChallengeId)
            .Match(challenge => challenge, () => throw new InvalidOperationException("Challenge missing."));

        _ = initialModule.AuthService.ConfirmVerificationCode(
            new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, code));

        Assert.False(initialModule.ChallengeRepository.TryUpdate(staleChallenge, staleChallenge.MarkExpired()));

        AuthModule reloadedModule = AuthModuleFactory.CreatePersistent(configuration, mailGateway, timeProvider);
        timeProvider.Advance(configuration.ResendCooldown);

        AuthResult<VerificationChallengeIssuedResult> duplicateNick = await reloadedModule.AuthService.CreateAccountAsync(
            new CreateAccountCommand("dup_user", "other@example.com", DefaultPassword),
            CancellationToken.None);
        AuthResult<VerificationChallengeIssuedResult> duplicateEmail = await reloadedModule.AuthService.CreateAccountAsync(
            new CreateAccountCommand("other_user", "dup@example.com", DefaultPassword),
            CancellationToken.None);

        Assert.Equal(AuthErrorCode.PlayerIdAlreadyExists, duplicateNick.Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.EmailAlreadyExists, duplicateEmail.Failure.ErrorCode);

        PasswordHash passwordHash = new Pbkdf2PasswordHasher(PasswordHash.MinimumIterations)
            .Hash(PlayerPassword.TryCreate(DefaultPassword).Value);
        PlayerAccount directDuplicateNick = PlayerAccount.CreatePending(
            PlayerId.Parse("dup_user"),
            EmailAddress.Parse("direct@example.com"),
            passwordHash,
            BaseTimestamp).Activate().Value;
        PlayerAccount directDuplicateEmail = PlayerAccount.CreatePending(
            PlayerId.Parse("direct_user"),
            EmailAddress.Parse("dup@example.com"),
            passwordHash,
            BaseTimestamp).Activate().Value;

        Assert.Equal(AuthErrorCode.PlayerIdAlreadyExists, reloadedModule.AccountRepository.TryCreate(directDuplicateNick).Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.EmailAlreadyExists, reloadedModule.AccountRepository.TryCreate(directDuplicateEmail).Failure.ErrorCode);
    }

    [Fact]
    public async Task SqliteRepositories_AllowOnlyOneWinnerUnderConcurrentVerification()
    {
        AuthConfiguration configuration = CreateTestConfiguration();
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule module = AuthModuleFactory.CreatePersistent(configuration, mailGateway, timeProvider);

        AuthResult<VerificationChallengeIssuedResult> issue = await module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("race_sqlite", "race@example.com", DefaultPassword),
            CancellationToken.None);
        string code = mailGateway.GetLastMessageFor(issue.Value.PlayerId).Code;

        Task<AuthResult<AuthenticationCompletedResult>>[] attempts = Enumerable
            .Range(0, 6)
            .Select(_ => Task.Run(() => module.AuthService.ConfirmVerificationCode(
                new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, code))))
            .ToArray();

        AuthResult<AuthenticationCompletedResult>[] results = await Task.WhenAll(attempts);

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.Equal(5, results.Count(result => result.IsFailure && result.Failure.ErrorCode == AuthErrorCode.ChallengeAlreadyUsed));
    }

    [Fact]
    public void AuthConfiguration_SupportsSqliteStoragePathOverride()
    {
        AuthConfiguration defaultConfiguration = AuthConfiguration.CreateDefault();
        Assert.Equal("data/auth-state.db", defaultConfiguration.StoragePath);

        AuthConfiguration overridden = AuthConfiguration.FromEnvironment(name =>
            name == AuthConfiguration.StoragePathEnvironmentVariable ? "custom/auth.db" : null);
        Assert.Equal("custom/auth.db", overridden.StoragePath);
    }

    [Fact]
    public void SqliteRepositories_RejectUnsupportedPersistedStatusValues()
    {
        SqliteAuthDatabase database = new(StorageFilePath);
        string timestamp = SqliteAuthDatabase.FormatTimestamp(BaseTimestamp);
        byte[] emptyBytes = new byte[16];
        byte[] hashBytes = new byte[32];

        _ = database.ExecuteNonQuery(
            "INSERT INTO player_accounts (player_id, email, password_salt, password_hash, password_iterations, created_at_utc, status) VALUES ('bad_acc', 'bad@example.com', $salt, $hash, 10000, $ts, 99);",
            parameters =>
            {
                _ = parameters.AddWithValue("$salt", emptyBytes);
                _ = parameters.AddWithValue("$hash", hashBytes);
                _ = parameters.AddWithValue("$ts", timestamp);
            });
        Assert.Throws<InvalidDataException>(() => new SqlitePlayerAccountRepository(database).FindByPlayerId(PlayerId.Parse("bad_acc")));

        Guid badChallengeId = Guid.NewGuid();
        _ = database.ExecuteNonQuery(
            "INSERT INTO verification_challenges (challenge_id, flow_type, player_id, email, password_salt, password_hash, password_iterations, code_hash, created_at_utc, expires_at_utc, failed_attempts, maximum_attempts, status) VALUES ($id, 0, 'bad_acc', 'bad@example.com', $salt, $hash, 10000, $hash, $ts, $ts, 0, 5, 99);",
            parameters =>
            {
                _ = parameters.AddWithValue("$id", badChallengeId.ToString("D"));
                _ = parameters.AddWithValue("$salt", emptyBytes);
                _ = parameters.AddWithValue("$hash", hashBytes);
                _ = parameters.AddWithValue("$ts", timestamp);
            });
        Assert.Throws<InvalidDataException>(() => new SqliteVerificationChallengeRepository(database).FindById(new VerificationChallengeId(badChallengeId)));

        Guid badSessionId = Guid.NewGuid();
        _ = database.ExecuteNonQuery(
            "INSERT INTO player_sessions (session_id, player_id, token_hash, issued_at_utc, expires_at_utc, status) VALUES ($id, 'bad_acc', $hash, $ts, $ts, 99);",
            parameters =>
            {
                _ = parameters.AddWithValue("$id", badSessionId.ToString("D"));
                _ = parameters.AddWithValue("$hash", hashBytes);
                _ = parameters.AddWithValue("$ts", timestamp);
            });
        Assert.Throws<InvalidDataException>(() => new SqlitePlayerSessionRepository(database).FindBySessionId(new SessionId(badSessionId)));
    }

    private AuthConfiguration CreateTestConfiguration() =>
        AuthConfiguration.CreateDefault() with
        {
            PasswordHashIterations = PasswordHash.MinimumIterations,
            StoragePath = StorageFilePath
        };
}
