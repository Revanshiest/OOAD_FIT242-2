using System.Collections.Concurrent;
using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryPlayerSessionRepository : IPlayerSessionRepository
{
    private readonly ConcurrentDictionary<SessionId, PlayerSession> _sessionsById = new();
    private readonly ConcurrentDictionary<string, SessionId> _sessionIdsByTokenHashKey = new(StringComparer.Ordinal);

    public void Save(PlayerSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _sessionsById[session.SessionId] = session;
        _sessionIdsByTokenHashKey[ConvertToKey(session.TokenHash)] = session.SessionId;
    }

    public Option<PlayerSession> FindBySessionId(SessionId sessionId) =>
        _sessionsById.TryGetValue(sessionId, out PlayerSession? session)
            ? Option<PlayerSession>.Some(session)
            : Option<PlayerSession>.None;

    public Option<PlayerSession> FindByTokenHash(ImmutableArray<byte> tokenHash) =>
        tokenHash.IsDefaultOrEmpty
            ? Option<PlayerSession>.None
            : _sessionIdsByTokenHashKey.TryGetValue(ConvertToKey(tokenHash), out SessionId sessionId)
                ? FindBySessionId(sessionId)
                : Option<PlayerSession>.None;

    public bool TryUpdate(PlayerSession expectedCurrent, PlayerSession updatedSession)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrent);
        ArgumentNullException.ThrowIfNull(updatedSession);

        return expectedCurrent.HasSameIdentity(updatedSession)
            && _sessionsById.TryGetValue(expectedCurrent.SessionId, out var stored)
            && stored.HasSameIdentity(expectedCurrent)
            && stored.ExpiresAtUtc == expectedCurrent.ExpiresAtUtc
            && stored.LifecycleState.Status == expectedCurrent.LifecycleState.Status
            && _sessionsById.TryUpdate(expectedCurrent.SessionId, updatedSession, stored);
    }

    private static string ConvertToKey(ImmutableArray<byte> tokenHash) =>
        Convert.ToHexStringLower(tokenHash.AsSpan());
}
