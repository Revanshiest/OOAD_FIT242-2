using GameServer.Auth.Domain;
using GameServer.Messaging;

namespace GameServer.Endpoint;

public interface IPlayerIdentityResolver
{
    Option<PlayerId> ResolvePlayerId(InboundMessage message);
}

public sealed class NullPlayerIdentityResolver : IPlayerIdentityResolver
{
    public Option<PlayerId> ResolvePlayerId(InboundMessage message) => Option<PlayerId>.None;
}
