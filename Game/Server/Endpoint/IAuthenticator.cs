using System.Collections.Frozen;

namespace GameServer.Endpoint;

using GameServer.Messaging;

public interface IAuthenticator
{
    bool TryAuthenticate(InboundMessage message);
}
