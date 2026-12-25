using System.Collections.Concurrent;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryLobbyEntryRepository : ILobbyEntryRepository
{
    private readonly ConcurrentDictionary<SessionId, LobbyEntry> _entriesBySessionId = new();

    public void Save(LobbyEntry lobbyEntry)
    {
        ArgumentNullException.ThrowIfNull(lobbyEntry);
        _entriesBySessionId[lobbyEntry.SessionId] = lobbyEntry;
    }

    public Option<LobbyEntry> FindBySessionId(SessionId sessionId) =>
        _entriesBySessionId.TryGetValue(sessionId, out LobbyEntry? lobbyEntry)
            ? Option<LobbyEntry>.Some(lobbyEntry)
            : Option<LobbyEntry>.None;

    public void RemoveBySessionId(SessionId sessionId) =>
        _entriesBySessionId.TryRemove(sessionId, out _);
}
