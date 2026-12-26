using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed record VerifiedIdentity(PlayerId PlayerId, AuthFlowType Purpose, DateTimeOffset VerifiedAtUtc,
    Action<IAuthDomainEventPublisher> PublishVerification);

public interface IIdentityVerification<in TProof>
{
    AuthResult<VerifiedIdentity> Verify(TProof proof);
}

public sealed class SessionAdmission(
    IAuthTransaction transactions,
    Func<EnterLobbyCommand, LobbyAdmissionResult> enterLobby,
    IAuthDomainEventPublisher events)
{
    public AuthResult<AuthenticationCompletedResult> Admit(VerifiedIdentity identity) =>
        Complete(() => AuthResult<VerifiedIdentity>.Success(identity));

    public AuthResult<AuthenticationCompletedResult> Complete(Func<AuthResult<VerifiedIdentity>> verify) =>
        transactions.Execute(() => verify().Map(identity =>
        {
            var admission = enterLobby(new EnterLobbyCommand(identity.PlayerId, identity.VerifiedAtUtc));
            return (Identity: identity, Admission: admission);
        })).Map(result =>
        {
            result.Identity.PublishVerification(events);
            var admission = result.Admission;
            events.Publish(new PlayerEnteredLobbyEvent(admission.LobbyEntry, result.Identity.VerifiedAtUtc));
            return new AuthenticationCompletedResult(admission.Session, admission.LobbyEntry, result.Identity.Purpose);
        });
}
