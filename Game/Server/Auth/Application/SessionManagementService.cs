using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class SessionManagementService(
    IPlayerSessionRepository sessionRepository,
    ILobbyEntryRepository lobbyEntryRepository,
    ISecretHasher secretHasher,
    IAuthDomainEventPublisher eventPublisher,
    TimeProvider timeProvider,
    IAuthTransaction transactions)
{
    private const int MaximumConcurrencyRetries = 8;

    private readonly IPlayerSessionRepository _sessionRepository =
        sessionRepository ?? throw new ArgumentNullException(nameof(sessionRepository));
    private readonly ILobbyEntryRepository _lobbyEntryRepository =
        lobbyEntryRepository ?? throw new ArgumentNullException(nameof(lobbyEntryRepository));
    private readonly ISecretHasher _secretHasher =
        secretHasher ?? throw new ArgumentNullException(nameof(secretHasher));
    private readonly IAuthDomainEventPublisher _eventPublisher =
        eventPublisher ?? throw new ArgumentNullException(nameof(eventPublisher));
    private readonly TimeProvider _timeProvider =
        timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public AuthResult<PlayerSession> ValidateSession(ValidateSessionCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return FindMatchingSession(command.RawAccessToken)
            .Bind(session => ValidateSessionAtCurrentTime(session, _timeProvider.GetUtcNow()));
    }

    public AuthResult<AuthUnit> RevokeSession(RevokeSessionCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return transactions.Execute(() => FindMatchingSession(command.RawAccessToken)
            .Bind(session => RevokeWithRetry(session, MaximumConcurrencyRetries)))
            .Map(session =>
            {
                _eventPublisher.Publish(new PlayerSessionRevokedEvent(session.SessionId, session.PlayerId, _timeProvider.GetUtcNow()));
                return new AuthUnit();
            });
    }

    public AuthResult<LobbyStatusResult> GetLobbyStatus(string rawAccessToken) =>
        ValidateSession(new ValidateSessionCommand(rawAccessToken))
            .Bind(session => _lobbyEntryRepository.FindBySessionId(session.SessionId).Match(
                lobbyEntry => AuthResult<LobbyStatusResult>.Success(
                    new LobbyStatusResult(
                        lobbyEntry.PlayerId,
                        lobbyEntry.SessionId,
                        lobbyEntry.EnteredAtUtc,
                        lobbyEntry.SessionExpiresAtUtc,
                        session.ResolveStatusAt(_timeProvider.GetUtcNow()))),
                () => AuthResult<LobbyStatusResult>.Fail(
                    AuthErrorCode.SessionNotFound,
                    "Lobby entry was not found for the session.")));

    private AuthResult<PlayerSession> FindMatchingSession(string? rawAccessToken)
    {
        string normalizedToken = (rawAccessToken ?? string.Empty).Trim();
        return string.IsNullOrEmpty(normalizedToken)
            ? AuthResult<PlayerSession>.Fail(
                AuthErrorCode.InvalidSessionToken,
                "Session access token must not be empty.")
            : MatchSessionByTokenHash(_secretHasher.HashSessionToken(normalizedToken));
    }

    private AuthResult<PlayerSession> MatchSessionByTokenHash(ImmutableArray<byte> tokenHash) =>
        _sessionRepository.FindByTokenHash(tokenHash).Match(
            session => _secretHasher.FixedTimeEquals(tokenHash.AsSpan(), session.TokenHash.AsSpan())
                ? AuthResult<PlayerSession>.Success(session)
                : AuthResult<PlayerSession>.Fail(
                    AuthErrorCode.InvalidSessionToken,
                    "Session access token is invalid."),
            () => AuthResult<PlayerSession>.Fail(
                AuthErrorCode.SessionNotFound,
                "Player session was not found."));

    private static AuthResult<PlayerSession> ValidateSessionAtCurrentTime(
        PlayerSession session,
        DateTimeOffset currentUtc) =>
        session.ValidateActiveAt(currentUtc);

    private AuthResult<PlayerSession> RevokeWithRetry(PlayerSession session, int remainingRetries)
    {
        PlayerSession revokedSession = session.Revoke();
        bool updatedAtomically = _sessionRepository.TryUpdate(session, revokedSession);

        return updatedAtomically
            ? CompleteRevocation(revokedSession)
            : RetryRevoke(session.SessionId, remainingRetries);
    }

    private AuthResult<PlayerSession> RetryRevoke(SessionId sessionId, int remainingRetries) =>
        remainingRetries > 1
            ? _sessionRepository.FindBySessionId(sessionId).Match(
                refreshedSession => RevokeWithRetry(refreshedSession, remainingRetries - 1),
                () => AuthResult<PlayerSession>.Fail(AuthErrorCode.SessionNotFound, "Player session was not found."))
            : AuthResult<PlayerSession>.Fail(AuthErrorCode.SessionRevoked, "Player session state changed concurrently.");

    private AuthResult<PlayerSession> CompleteRevocation(PlayerSession revokedSession)
    {
        _lobbyEntryRepository.RemoveBySessionId(revokedSession.SessionId);
        return AuthResult<PlayerSession>.Success(revokedSession);
    }
}
