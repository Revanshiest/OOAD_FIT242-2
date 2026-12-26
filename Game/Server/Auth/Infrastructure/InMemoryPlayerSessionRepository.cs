using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using static GameServer.Auth.Infrastructure.MemoryAuthDatabase;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryPlayerSessionRepository : IPlayerSessionRepository
{
    private readonly MemoryAuthDatabase _database;

    public InMemoryPlayerSessionRepository() : this(new MemoryAuthDatabase())
    {
    }

    internal InMemoryPlayerSessionRepository(MemoryAuthDatabase database) => _database = database;

    public void Save(PlayerSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _database.Write(data => data with
        {
            Sessions = data.Sessions.Add(session.SessionId, session),
            Tokens = data.Tokens.Add(Convert.ToHexString(session.TokenHash.AsSpan()), session.SessionId)
        });
    }

    public Option<PlayerSession> FindBySessionId(SessionId sessionId) =>
        _database.Read(data => Optional(data.Sessions.GetValueOrDefault(sessionId)));

    public Option<PlayerSession> FindByTokenHash(ImmutableArray<byte> tokenHash) =>
        _database.Read(data => data.Tokens.TryGetValue(Convert.ToHexString(tokenHash.AsSpan()), out var sessionId)
            ? Optional(data.Sessions.GetValueOrDefault(sessionId)) : Option<PlayerSession>.None);

    public bool TryUpdate(PlayerSession expectedCurrent, PlayerSession updatedSession)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrent);
        ArgumentNullException.ThrowIfNull(updatedSession);
        return expectedCurrent.HasSameIdentity(updatedSession)
            && _database.TryWrite(data => data.Sessions.TryGetValue(expectedCurrent.SessionId, out var stored)
                && stored.HasSameIdentity(expectedCurrent)
                && stored.ExpiresAtUtc == expectedCurrent.ExpiresAtUtc
                && stored.LifecycleState.Status == expectedCurrent.LifecycleState.Status,
                data => data with { Sessions = data.Sessions.SetItem(updatedSession.SessionId, updatedSession) });
    }
}
