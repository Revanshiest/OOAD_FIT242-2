using GameServer.Messaging;

namespace GameServer.Endpoint;

public interface IMessageAuthentication
{
    InboundMessage? Authenticate(InboundMessage message);
}

internal static class MessageAuthentication
{
    public static Func<InboundMessage, InboundMessage?> Bind(IAuthenticator authenticator)
    {
        if (authenticator is IMessageAuthentication strategy)
        {
            return strategy.Authenticate;
        }

        if (authenticator is IPlayerIdentityResolver identities)
        {
            return message => identities.ResolvePlayerId(message).Match(
                player => message with { AuthenticatedPlayerId = player.Value }, () => (InboundMessage?)null);
        }

        return message => authenticator.TryAuthenticate(message) ? message with { AuthenticatedPlayerId = null } : null;
    }
}
