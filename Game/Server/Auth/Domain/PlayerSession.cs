using System.Collections.Immutable;

namespace GameServer.Auth.Domain;

public sealed record PlayerSession
{
    public PlayerSession(
        SessionId sessionId,
        PlayerId playerId,
        ImmutableArray<byte> tokenHash,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        ISessionLifecycleState lifecycleState)
    {
        ArgumentNullException.ThrowIfNull(lifecycleState);

        if (tokenHash.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Session token hash must not be empty.", nameof(tokenHash));
        }

        if (expiresAtUtc < issuedAtUtc)
        {
            throw new ArgumentException("Session expiration must not precede issuance timestamp.", nameof(expiresAtUtc));
        }

        SessionId = sessionId;
        PlayerId = playerId;
        TokenHash = tokenHash;
        IssuedAtUtc = issuedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        LifecycleState = lifecycleState;
    }

    public SessionId SessionId { get; init; }
    public PlayerId PlayerId { get; init; }
    public ImmutableArray<byte> TokenHash { get; init; }
    public DateTimeOffset IssuedAtUtc { get; init; }
    public DateTimeOffset ExpiresAtUtc { get; init; }
    public ISessionLifecycleState LifecycleState { get; init; }

    public bool HasSameIdentity(PlayerSession other) =>
        SessionId == other.SessionId && PlayerId == other.PlayerId &&
        IssuedAtUtc == other.IssuedAtUtc && TokenHash.AsSpan().SequenceEqual(other.TokenHash.AsSpan());

    public bool IsExpiredAt(DateTimeOffset currentUtc) => currentUtc > ExpiresAtUtc;

    public AuthResult<PlayerSession> ValidateActiveAt(DateTimeOffset currentUtc) =>
        LifecycleState.EnsureActive().Bind(_ =>
            IsExpiredAt(currentUtc)
                ? AuthResult<PlayerSession>.Fail(AuthErrorCode.SessionExpired, "Player session has expired.")
                : AuthResult<PlayerSession>.Success(this));

    public PlayerSession Revoke() => this with { LifecycleState = LifecycleState.Revoke() };

    public SessionLifecycleStatus ResolveStatusAt(DateTimeOffset currentUtc) =>
        LifecycleState.Status == SessionLifecycleStatus.Active && IsExpiredAt(currentUtc)
            ? SessionLifecycleStatus.Expired
            : LifecycleState.Status;
}
