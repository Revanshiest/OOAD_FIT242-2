namespace GameServer.Auth.Domain;

public enum ChallengeLifecycleStatus
{
    Pending = 0,
    Verified = 1,
    Exhausted = 2,
    Expired = 3,
    Delivering = 4
}

public interface IChallengeLifecycleState
{
    ChallengeLifecycleStatus Status { get; }
    AuthResult<IChallengeLifecycleState> EnsureCanVerify();
    AuthResult<IChallengeLifecycleState> MarkVerified();
    AuthResult<IChallengeLifecycleState> MarkExhausted();
    AuthResult<IChallengeLifecycleState> MarkExpired();
}

public sealed class DeliveringChallengeState : IChallengeLifecycleState
{
    public ChallengeLifecycleStatus Status => ChallengeLifecycleStatus.Delivering;

    public AuthResult<IChallengeLifecycleState> EnsureCanVerify() =>
        AuthResult<IChallengeLifecycleState>.Fail(AuthErrorCode.ChallengeNotFound, "Verification is not available.");

    public AuthResult<IChallengeLifecycleState> MarkVerified() => EnsureCanVerify();
    public AuthResult<IChallengeLifecycleState> MarkExhausted() => EnsureCanVerify();
    public AuthResult<IChallengeLifecycleState> MarkExpired() =>
        AuthResult<IChallengeLifecycleState>.Success(new ExpiredChallengeState());
}

public sealed class PendingChallengeState : IChallengeLifecycleState
{
    public ChallengeLifecycleStatus Status => ChallengeLifecycleStatus.Pending;

    public AuthResult<IChallengeLifecycleState> EnsureCanVerify() =>
        AuthResult<IChallengeLifecycleState>.Success(this);

    public AuthResult<IChallengeLifecycleState> MarkVerified() =>
        AuthResult<IChallengeLifecycleState>.Success(new VerifiedChallengeState());

    public AuthResult<IChallengeLifecycleState> MarkExhausted() =>
        AuthResult<IChallengeLifecycleState>.Success(new ExhaustedChallengeState());

    public AuthResult<IChallengeLifecycleState> MarkExpired() =>
        AuthResult<IChallengeLifecycleState>.Success(new ExpiredChallengeState());
}

public sealed class VerifiedChallengeState : IChallengeLifecycleState
{
    private static readonly AuthFailure AlreadyUsedFailure = AuthFailure.Create(
        AuthErrorCode.ChallengeAlreadyUsed,
        "Verification code has already been used.");

    public ChallengeLifecycleStatus Status => ChallengeLifecycleStatus.Verified;

    public AuthResult<IChallengeLifecycleState> EnsureCanVerify() =>
        AuthResult<IChallengeLifecycleState>.Fail(AlreadyUsedFailure);

    public AuthResult<IChallengeLifecycleState> MarkVerified() =>
        AuthResult<IChallengeLifecycleState>.Fail(AlreadyUsedFailure);

    public AuthResult<IChallengeLifecycleState> MarkExhausted() =>
        AuthResult<IChallengeLifecycleState>.Fail(AlreadyUsedFailure);

    public AuthResult<IChallengeLifecycleState> MarkExpired() =>
        AuthResult<IChallengeLifecycleState>.Fail(AlreadyUsedFailure);
}

public sealed class ExhaustedChallengeState : IChallengeLifecycleState
{
    private static readonly AuthFailure AttemptsExhaustedFailure = AuthFailure.Create(
        AuthErrorCode.ChallengeAttemptsExhausted,
        "Verification attempt limit has been exceeded.");

    public ChallengeLifecycleStatus Status => ChallengeLifecycleStatus.Exhausted;

    public AuthResult<IChallengeLifecycleState> EnsureCanVerify() =>
        AuthResult<IChallengeLifecycleState>.Fail(AttemptsExhaustedFailure);

    public AuthResult<IChallengeLifecycleState> MarkVerified() =>
        AuthResult<IChallengeLifecycleState>.Fail(AttemptsExhaustedFailure);

    public AuthResult<IChallengeLifecycleState> MarkExhausted() =>
        AuthResult<IChallengeLifecycleState>.Success(this);

    public AuthResult<IChallengeLifecycleState> MarkExpired() =>
        AuthResult<IChallengeLifecycleState>.Fail(AttemptsExhaustedFailure);
}

public sealed class ExpiredChallengeState : IChallengeLifecycleState
{
    private static readonly AuthFailure ExpiredFailure = AuthFailure.Create(
        AuthErrorCode.ChallengeExpired,
        "Verification code has expired.");

    public ChallengeLifecycleStatus Status => ChallengeLifecycleStatus.Expired;

    public AuthResult<IChallengeLifecycleState> EnsureCanVerify() =>
        AuthResult<IChallengeLifecycleState>.Fail(ExpiredFailure);

    public AuthResult<IChallengeLifecycleState> MarkVerified() =>
        AuthResult<IChallengeLifecycleState>.Fail(ExpiredFailure);

    public AuthResult<IChallengeLifecycleState> MarkExhausted() =>
        AuthResult<IChallengeLifecycleState>.Fail(ExpiredFailure);

    public AuthResult<IChallengeLifecycleState> MarkExpired() =>
        AuthResult<IChallengeLifecycleState>.Success(this);
}
