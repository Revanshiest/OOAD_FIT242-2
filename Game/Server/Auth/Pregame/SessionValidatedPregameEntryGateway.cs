using GameServer.Auth.Application;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Pregame;

public sealed class SessionValidatedPregameEntryGateway(SessionManagementService sessionManagementService)
    : IPregameEntryGateway
{
    private readonly SessionManagementService _sessionManagementService =
        sessionManagementService ?? throw new ArgumentNullException(nameof(sessionManagementService));

    public AuthResult<AuthenticatedPlayerContext> Authorize(string rawAccessToken) =>
        _sessionManagementService
            .ValidateSession(new ValidateSessionCommand(rawAccessToken))
            .Map(AuthenticatedPlayerContext.FromSession);
}
