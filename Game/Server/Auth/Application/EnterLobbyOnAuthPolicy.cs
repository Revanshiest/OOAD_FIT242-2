using System.Collections.Concurrent;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class EnterLobbyOnAuthPolicy(EnterLobbyCommandHandler enterLobbyCommandHandler)
    : IAuthDomainEventHandler<PlayerAuthenticatedOnRegistrationEvent>,
      IAuthDomainEventHandler<PlayerAuthorizedOnLoginEvent>
{
    private readonly EnterLobbyCommandHandler _enterLobbyCommandHandler =
        enterLobbyCommandHandler ?? throw new ArgumentNullException(nameof(enterLobbyCommandHandler));
    private readonly ConcurrentDictionary<PlayerId, LobbyAdmissionResult> _latestAdmissionByPlayerId = new();

    public void Handle(PlayerAuthenticatedOnRegistrationEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        AdmitPlayerToLobby(new EnterLobbyCommand(domainEvent.PlayerId, domainEvent.Email, domainEvent.OccurredAtUtc));
    }

    public void Handle(PlayerAuthorizedOnLoginEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        AdmitPlayerToLobby(new EnterLobbyCommand(domainEvent.PlayerId, domainEvent.Email, domainEvent.OccurredAtUtc));
    }

    public Option<LobbyAdmissionResult> TakeLatestAdmission(PlayerId playerId) =>
        _latestAdmissionByPlayerId.TryRemove(playerId, out LobbyAdmissionResult? admission)
            ? Option<LobbyAdmissionResult>.Some(admission)
            : Option<LobbyAdmissionResult>.None;

    private void AdmitPlayerToLobby(EnterLobbyCommand command)
    {
        LobbyAdmissionResult admission = _enterLobbyCommandHandler.Handle(command);
        _latestAdmissionByPlayerId[command.PlayerId] = admission;
    }
}
