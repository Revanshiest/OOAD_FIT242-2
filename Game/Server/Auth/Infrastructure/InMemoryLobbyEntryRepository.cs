using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using static GameServer.Auth.Infrastructure.MemoryAuthDatabase;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryLobbyEntryRepository : ILobbyEntryRepository
{
    private readonly MemoryAuthDatabase _database;

    public InMemoryLobbyEntryRepository() : this(new MemoryAuthDatabase())
    {
    }

    internal InMemoryLobbyEntryRepository(MemoryAuthDatabase database) => _database = database;

    public void Save(LobbyEntry lobbyEntry)
    {
        ArgumentNullException.ThrowIfNull(lobbyEntry);
        _database.Write(data => data with { Lobby = data.Lobby.SetItem(lobbyEntry.SessionId, lobbyEntry) });
    }

    public Option<LobbyEntry> FindBySessionId(SessionId sessionId) =>
        _database.Read(data => Optional(data.Lobby.GetValueOrDefault(sessionId)));

    public void RemoveBySessionId(SessionId sessionId) =>
        _database.Write(data => data with { Lobby = data.Lobby.Remove(sessionId) });
}
