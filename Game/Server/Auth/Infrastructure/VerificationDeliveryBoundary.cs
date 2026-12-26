using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

internal sealed class VerificationDeliveryBoundary(IVerificationDelivery transport) : IVerificationDelivery
{
    public async Task<AuthResult<AuthUnit>> DeliverAsync(VerificationNotice notice, CancellationToken cancellationToken)
    {
        try
        {
            return await transport.DeliverAsync(notice, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            global::Game.OperationFailures.Record("verification.deliver", exception, notice.PlayerId.Value);
            return AuthResult<AuthUnit>.Fail(AuthErrorCode.DeliveryUnconfirmed, "Verification delivery was not confirmed.");
        }
    }
}
