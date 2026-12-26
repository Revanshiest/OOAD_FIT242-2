using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public sealed record VerificationNotice(VerificationChallengeId Attempt, PlayerId PlayerId,
    AuthFlowType Purpose, DateTimeOffset ExpiresAtUtc, string Code);

public interface IVerificationDelivery
{
    Task<AuthResult<AuthUnit>> DeliverAsync(VerificationNotice notice, CancellationToken cancellationToken);
}
