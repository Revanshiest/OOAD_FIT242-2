using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public interface IVerificationCodeMailGateway
{
    Task<AuthResult<AuthUnit>> SendVerificationCodeAsync(
        VerificationCodeEmailMessage message,
        CancellationToken cancellationToken);
}
