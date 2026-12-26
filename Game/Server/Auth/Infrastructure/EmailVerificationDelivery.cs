using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class EmailVerificationDelivery(
    IVerificationChallengeRepository attempts, IVerificationCodeMailGateway gateway) : IVerificationDelivery
{
    public Task<AuthResult<AuthUnit>> DeliverAsync(VerificationNotice notice, CancellationToken cancellationToken) =>
        attempts.FindById(notice.Attempt).Match(
            attempt => gateway.SendVerificationCodeAsync(
                new(attempt.Email, notice.PlayerId, notice.Code, notice.Purpose, notice.ExpiresAtUtc), cancellationToken),
            () => Task.FromResult(AuthResult<AuthUnit>.Fail(AuthErrorCode.ChallengeNotFound,
                "Verification request was not found.")));
}
