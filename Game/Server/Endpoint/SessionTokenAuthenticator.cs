using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Messaging;

namespace GameServer.Endpoint;

public sealed class SessionTokenAuthenticator(SessionManagementService sessionManagementService)
    : IAuthenticator, IPlayerIdentityResolver
{
    private readonly SessionManagementService _sessionManagementService =
        sessionManagementService ?? throw new ArgumentNullException(nameof(sessionManagementService));

    public bool TryAuthenticate(InboundMessage message) => ResolvePlayerId(message).IsSome;

    public Option<PlayerId> ResolvePlayerId(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return string.IsNullOrWhiteSpace(message.AuthToken)
            ? Option<PlayerId>.None
            : _sessionManagementService
                .ValidateSession(new ValidateSessionCommand(message.AuthToken))
                .Match(
                    session => Option<PlayerId>.Some(session.PlayerId),
                    _ => Option<PlayerId>.None);
    }
}
