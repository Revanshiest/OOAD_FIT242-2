namespace GameServer.Auth.Domain;

public enum SessionLifecycleStatus
{
    Active = 0,
    Revoked = 1,
    Expired = 2
}

public interface ISessionLifecycleState
{
    SessionLifecycleStatus Status { get; }
    AuthResult<ISessionLifecycleState> EnsureActive();
    ISessionLifecycleState Revoke();
    ISessionLifecycleState Expire();
}

public sealed class ActiveSessionState : ISessionLifecycleState
{
    public SessionLifecycleStatus Status => SessionLifecycleStatus.Active;

    public AuthResult<ISessionLifecycleState> EnsureActive() =>
        AuthResult<ISessionLifecycleState>.Success(this);

    public ISessionLifecycleState Revoke() => new RevokedSessionState();

    public ISessionLifecycleState Expire() => new ExpiredSessionState();
}

public sealed class RevokedSessionState : ISessionLifecycleState
{
    private static readonly AuthFailure RevokedFailure = AuthFailure.Create(
        AuthErrorCode.SessionRevoked,
        "Player session has been revoked.");

    public SessionLifecycleStatus Status => SessionLifecycleStatus.Revoked;

    public AuthResult<ISessionLifecycleState> EnsureActive() =>
        AuthResult<ISessionLifecycleState>.Fail(RevokedFailure);

    public ISessionLifecycleState Revoke() => this;

    public ISessionLifecycleState Expire() => this;
}

public sealed class ExpiredSessionState : ISessionLifecycleState
{
    private static readonly AuthFailure ExpiredFailure = AuthFailure.Create(
        AuthErrorCode.SessionExpired,
        "Player session has expired.");

    public SessionLifecycleStatus Status => SessionLifecycleStatus.Expired;

    public AuthResult<ISessionLifecycleState> EnsureActive() =>
        AuthResult<ISessionLifecycleState>.Fail(ExpiredFailure);

    public ISessionLifecycleState Revoke() => new RevokedSessionState();

    public ISessionLifecycleState Expire() => this;
}
