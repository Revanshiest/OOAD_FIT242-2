using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public interface ILobbyEntryRepository
{
    void Save(LobbyEntry lobbyEntry);
    Option<LobbyEntry> FindBySessionId(SessionId sessionId);
    void RemoveBySessionId(SessionId sessionId);
}
