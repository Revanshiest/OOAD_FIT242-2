using System.Collections.Immutable;

namespace GameServer.Auth.Domain;

public sealed record VerificationChallenge
{
    public VerificationChallenge(
        VerificationChallengeId challengeId,
        AuthFlowType flowType,
        PlayerId playerId,
        EmailAddress email,
        PasswordHash pendingPasswordHash,
        ImmutableArray<byte> codeHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        int failedAttempts,
        int maximumAttempts,
        IChallengeLifecycleState lifecycleState)
    {
        ArgumentNullException.ThrowIfNull(pendingPasswordHash);
        ArgumentNullException.ThrowIfNull(lifecycleState);
        ArgumentOutOfRangeException.ThrowIfNegative(failedAttempts);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumAttempts, 1);

        if (codeHash.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Verification code hash must not be empty.", nameof(codeHash));
        }

        if (expiresAtUtc < createdAtUtc)
        {
            throw new ArgumentException("Expiration timestamp must not precede creation timestamp.", nameof(expiresAtUtc));
        }

        ChallengeId = challengeId;
        FlowType = flowType;
        PlayerId = playerId;
        Email = email;
        PendingPasswordHash = pendingPasswordHash;
        CodeHash = codeHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        FailedAttempts = failedAttempts;
        MaximumAttempts = maximumAttempts;
        LifecycleState = lifecycleState;
    }

    public VerificationChallengeId ChallengeId { get; init; }
    public AuthFlowType FlowType { get; init; }
    public PlayerId PlayerId { get; init; }
    public EmailAddress Email { get; init; }
    public PasswordHash PendingPasswordHash { get; init; }
    public ImmutableArray<byte> CodeHash { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset ExpiresAtUtc { get; init; }
    public int FailedAttempts { get; init; }
    public int MaximumAttempts { get; init; }
    public IChallengeLifecycleState LifecycleState { get; init; }

    public bool IsExpiredAt(DateTimeOffset currentUtc) => currentUtc > ExpiresAtUtc;

    public AuthResult<VerificationChallenge> EnsureCanVerifyAt(DateTimeOffset currentUtc) =>
        LifecycleState.EnsureCanVerify().Bind(_ =>
            IsExpiredAt(currentUtc)
                ? AuthResult<VerificationChallenge>.Fail(
                    AuthErrorCode.ChallengeExpired,
                    "Verification code has expired.")
                : AuthResult<VerificationChallenge>.Success(this));

    public AuthResult<VerificationChallenge> MarkVerified() =>
        LifecycleState.MarkVerified().Map(nextState => this with { LifecycleState = nextState });

    public VerificationChallenge MarkExpired() =>
        LifecycleState.MarkExpired().Match(
            nextState => this with { LifecycleState = nextState },
            _ => this);

    public VerificationChallenge RegisterFailedAttempt()
    {
        int nextFailedAttemptCount = FailedAttempts + 1;
        bool isExhausted = nextFailedAttemptCount >= MaximumAttempts;
        IChallengeLifecycleState nextLifecycleState = isExhausted
            ? LifecycleState.MarkExhausted().Match(state => state, _ => LifecycleState)
            : LifecycleState;

        return this with
        {
            FailedAttempts = nextFailedAttemptCount,
            LifecycleState = nextLifecycleState
        };
    }
}
