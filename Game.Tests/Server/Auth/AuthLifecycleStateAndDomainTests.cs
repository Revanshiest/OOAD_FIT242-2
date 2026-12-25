using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

public class AuthLifecycleStateAndDomainTests
{
    private static readonly DateTimeOffset BaseTimestamp = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Option_MapsBindsAndMatchesValues()
    {
        Option<int> some = Option<int>.Some(10);
        Option<int> none = Option<int>.None;

        Assert.True(some.IsSome);
        Assert.False(some.IsNone);
        Assert.Equal(20, some.Map(value => value * 2).GetValueOrDefault(0));
        Assert.Equal(15, some.Bind(value => Option<int>.Some(value + 5)).GetValueOrDefault(0));
        Assert.Equal(99, none.Map(value => value * 2).GetValueOrDefault(99));
        Assert.Equal(99, none.Bind(value => Option<int>.Some(value + 5)).GetValueOrDefault(99));
        Assert.Equal("none", none.Match(value => value.ToString(), () => "none"));
    }

    [Fact]
    public void AuthResult_GuardsAccessToValueAndFailure()
    {
        AuthResult<string> success = AuthResult<string>.Success("ok");
        AuthResult<string> failure = AuthResult<string>.Fail(AuthErrorCode.AccountNotFound, "Not found.");

        Assert.Equal("ok", success.Value);
        Assert.Throws<InvalidOperationException>(() => success.Failure);
        Assert.Equal(AuthErrorCode.AccountNotFound, failure.Failure.ErrorCode);
        Assert.Throws<InvalidOperationException>(() => failure.Value);
        Assert.Equal("OK", success.Map(value => value.ToUpperInvariant()).Value);
        Assert.True(failure.Map(value => value.ToUpperInvariant()).IsFailure);
    }

    [Fact]
    public void AccountLifecycleStates_TransitionFromPendingToActive()
    {
        PasswordHash passwordHash = new Pbkdf2PasswordHasher(PasswordHash.MinimumIterations)
            .Hash(PlayerPassword.TryCreate("StrongPass123").Value);
        PlayerAccount pending = PlayerAccount.CreatePending(
            PlayerId.Parse("hero_one"),
            EmailAddress.Parse("hero@example.com"),
            passwordHash,
            BaseTimestamp);

        Assert.Equal(AccountLifecycleStatus.PendingVerification, pending.LifecycleState.Status);

        PlayerAccount active = pending.Activate().Value;
        Assert.Equal(AccountLifecycleStatus.Active, active.LifecycleState.Status);
        Assert.Equal(AccountLifecycleStatus.Active, active.Activate().Value.LifecycleState.Status);
    }

    [Fact]
    public void ChallengeLifecycleStates_EnforceTerminalStateInvariants()
    {
        PendingChallengeState pendingState = new();
        VerifiedChallengeState verifiedState = new();
        ExhaustedChallengeState exhaustedState = new();
        ExpiredChallengeState expiredState = new();

        Assert.Equal(ChallengeLifecycleStatus.Verified, pendingState.MarkVerified().Value.Status);
        Assert.Equal(ChallengeLifecycleStatus.Exhausted, pendingState.MarkExhausted().Value.Status);
        Assert.Equal(ChallengeLifecycleStatus.Expired, pendingState.MarkExpired().Value.Status);

        Assert.Equal(AuthErrorCode.ChallengeAlreadyUsed, verifiedState.EnsureCanVerify().Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeAlreadyUsed, verifiedState.MarkVerified().Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeAlreadyUsed, verifiedState.MarkExhausted().Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeAlreadyUsed, verifiedState.MarkExpired().Failure.ErrorCode);

        Assert.Equal(AuthErrorCode.ChallengeAttemptsExhausted, exhaustedState.EnsureCanVerify().Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeAttemptsExhausted, exhaustedState.MarkVerified().Failure.ErrorCode);
        Assert.Equal(ChallengeLifecycleStatus.Exhausted, exhaustedState.MarkExhausted().Value.Status);
        Assert.Equal(AuthErrorCode.ChallengeAttemptsExhausted, exhaustedState.MarkExpired().Failure.ErrorCode);

        Assert.Equal(AuthErrorCode.ChallengeExpired, expiredState.EnsureCanVerify().Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeExpired, expiredState.MarkVerified().Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.ChallengeExpired, expiredState.MarkExhausted().Failure.ErrorCode);
        Assert.Equal(ChallengeLifecycleStatus.Expired, expiredState.MarkExpired().Value.Status);
    }

    [Fact]
    public void SessionLifecycleStates_ResolveExpirationAndRevocation()
    {
        ImmutableArray<byte> tokenHash = new byte[] { 1, 2, 3 }.ToImmutableArray();
        PlayerSession session = new(
            SessionId.New(),
            PlayerId.Parse("player_one"),
            tokenHash,
            BaseTimestamp,
            BaseTimestamp.AddMinutes(10),
            new ActiveSessionState());

        Assert.Equal(SessionLifecycleStatus.Active, session.ResolveStatusAt(BaseTimestamp.AddMinutes(10)));
        Assert.Equal(SessionLifecycleStatus.Expired, session.ResolveStatusAt(BaseTimestamp.AddMinutes(10).AddMilliseconds(1)));
        Assert.True(new ActiveSessionSpecification(BaseTimestamp.AddMinutes(10)).IsSatisfiedBy(session));
        Assert.False(new ActiveSessionSpecification(BaseTimestamp.AddMinutes(10).AddMilliseconds(1)).IsSatisfiedBy(session));

        PlayerSession revoked = session.Revoke();
        Assert.Equal(SessionLifecycleStatus.Revoked, revoked.ResolveStatusAt(BaseTimestamp));
        Assert.Equal(AuthErrorCode.SessionRevoked, revoked.ValidateActiveAt(BaseTimestamp).Failure.ErrorCode);
        Assert.Equal(SessionLifecycleStatus.Revoked, revoked.LifecycleState.Expire().Status);
        ExpiredSessionState expiredState = new();
        Assert.Equal(SessionLifecycleStatus.Revoked, expiredState.Revoke().Status);
        Assert.Equal(SessionLifecycleStatus.Expired, expiredState.Expire().Status);
        Assert.Equal(AuthErrorCode.SessionExpired, expiredState.EnsureActive().Failure.ErrorCode);
    }

    [Fact]
    public void CryptographicSecretGenerator_ProducesValidOtpAndUniqueTokens()
    {
        CryptographicSecretGenerator generator = new();

        string code = generator.GenerateNumericCode(6);
        string firstToken = generator.GenerateSessionToken();
        string secondToken = generator.GenerateSessionToken();

        Assert.Equal(6, code.Length);
        Assert.True(code.All(char.IsAsciiDigit));
        Assert.Equal(64, firstToken.Length);
        Assert.NotEqual(firstToken, secondToken);
    }

    [Fact]
    public void Sha256ContextSecretHasher_BindsOtpHashToChallengeAndPlayer()
    {
        Sha256ContextSecretHasher hasher = new();
        VerificationChallengeId firstChallenge = VerificationChallengeId.New();
        VerificationChallengeId secondChallenge = VerificationChallengeId.New();
        PlayerId firstPlayer = PlayerId.Parse("player_one");
        PlayerId secondPlayer = PlayerId.Parse("player_two");

        ImmutableArray<byte> baselineHash = hasher.HashVerificationCode(new VerificationCodeHashContext(firstChallenge, firstPlayer, "123456"));
        ImmutableArray<byte> sameContextHash = hasher.HashVerificationCode(new VerificationCodeHashContext(firstChallenge, firstPlayer, "123456"));
        ImmutableArray<byte> differentChallengeHash = hasher.HashVerificationCode(new VerificationCodeHashContext(secondChallenge, firstPlayer, "123456"));
        ImmutableArray<byte> differentPlayerHash = hasher.HashVerificationCode(new VerificationCodeHashContext(firstChallenge, secondPlayer, "123456"));
        ImmutableArray<byte> differentCodeHash = hasher.HashVerificationCode(new VerificationCodeHashContext(firstChallenge, firstPlayer, "654321"));

        Assert.True(hasher.FixedTimeEquals(baselineHash.AsSpan(), sameContextHash.AsSpan()));
        Assert.False(hasher.FixedTimeEquals(baselineHash.AsSpan(), differentChallengeHash.AsSpan()));
        Assert.False(hasher.FixedTimeEquals(baselineHash.AsSpan(), differentPlayerHash.AsSpan()));
        Assert.False(hasher.FixedTimeEquals(baselineHash.AsSpan(), differentCodeHash.AsSpan()));
        Assert.False(hasher.FixedTimeEquals(ReadOnlySpan<byte>.Empty, baselineHash.AsSpan()));
    }

    [Fact]
    public void VerificationChallenge_ValidatesBoundaryArgumentsAndExpiration()
    {
        ImmutableArray<byte> codeHash = new byte[] { 7, 8, 9 }.ToImmutableArray();
        PasswordHash passwordHash = new Pbkdf2PasswordHasher(PasswordHash.MinimumIterations)
            .Hash(PlayerPassword.TryCreate("StrongPass123").Value);
        Assert.Throws<ArgumentException>(() => new VerificationChallenge(
            VerificationChallengeId.New(),
            AuthFlowType.Registration,
            PlayerId.Parse("player_one"),
            EmailAddress.Parse("player@example.com"),
            passwordHash,
            ImmutableArray<byte>.Empty,
            BaseTimestamp,
            BaseTimestamp.AddMinutes(5),
            0,
            5,
            new PendingChallengeState()));

        Assert.Throws<ArgumentException>(() => new VerificationChallenge(
            VerificationChallengeId.New(),
            AuthFlowType.Registration,
            PlayerId.Parse("player_one"),
            EmailAddress.Parse("player@example.com"),
            passwordHash,
            codeHash,
            BaseTimestamp,
            BaseTimestamp.AddSeconds(-1),
            0,
            5,
            new PendingChallengeState()));

        VerificationChallenge challenge = new(
            VerificationChallengeId.New(),
            AuthFlowType.Registration,
            PlayerId.Parse("player_one"),
            EmailAddress.Parse("player@example.com"),
            passwordHash,
            codeHash,
            BaseTimestamp,
            BaseTimestamp.AddMinutes(5),
            0,
            5,
            new PendingChallengeState());

        Assert.True(new ChallengeNotExpiredSpecification(BaseTimestamp.AddMinutes(5)).IsSatisfiedBy(challenge));
        Assert.False(new ChallengeNotExpiredSpecification(BaseTimestamp.AddMinutes(5).AddMilliseconds(1)).IsSatisfiedBy(challenge));
        Assert.Equal(ChallengeLifecycleStatus.Expired, challenge.MarkExpired().LifecycleState.Status);
    }

    [Fact]
    public void PlayerPassword_And_Pbkdf2PasswordHasher_ValidateAndVerifyWithoutExposingSecrets()
    {
        Assert.Equal(AuthErrorCode.InvalidPassword, PlayerPassword.TryCreate("").Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidPassword, PlayerPassword.TryCreate("        ").Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidPassword, PlayerPassword.TryCreate("1234567").Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidPassword, PlayerPassword.TryCreate(new string('a', PlayerPassword.MaximumLength + 1)).Failure.ErrorCode);

        PlayerPassword password = PlayerPassword.TryCreate("ValidPass123").Value;
        Assert.Equal("[REDACTED]", password.ToString());

        Pbkdf2PasswordHasher hasher = new(PasswordHash.MinimumIterations);
        PasswordHash hash = hasher.Hash(password);

        Assert.Equal("[REDACTED]", hash.ToString());
        Assert.True(hasher.Verify("ValidPass123", hash));
        Assert.False(hasher.Verify("WrongPass123", hash));
        Assert.False(hasher.Verify("", hash));
        Assert.False(hasher.VerifyAgainstDummy("ValidPass123"));
        Assert.Throws<ArgumentException>(() => new PasswordHash(ImmutableArray<byte>.Empty, hash.Hash, PasswordHash.MinimumIterations));
        Assert.Throws<ArgumentException>(() => new PasswordHash(hash.Salt, ImmutableArray<byte>.Empty, PasswordHash.MinimumIterations));
    }
}
