using GameServer.Auth.Domain;
using GameServer.Messaging;

namespace GameServer.Endpoint;

public interface IPlayerIdentityResolver
{
    Option<PlayerId> ResolvePlayerId(InboundMessage message);
}
