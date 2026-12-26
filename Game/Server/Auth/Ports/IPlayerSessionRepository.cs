using System.Collections.Immutable;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public interface IPlayerSessionRepository
{
    void Save(PlayerSession session);
    Option<PlayerSession> FindBySessionId(SessionId sessionId);
    Option<PlayerSession> FindByTokenHash(ImmutableArray<byte> tokenHash);
    bool TryUpdate(PlayerSession expectedCurrent, PlayerSession updatedSession);
}
