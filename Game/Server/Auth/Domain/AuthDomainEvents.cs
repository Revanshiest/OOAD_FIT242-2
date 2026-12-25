namespace GameServer.Auth.Domain;

public interface IAuthDomainEvent
{
    DateTimeOffset OccurredAtUtc { get; }
}

public sealed record PlayerAuthenticatedOnRegistrationEvent(
    PlayerId PlayerId,
    EmailAddress Email,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record PlayerAuthorizedOnLoginEvent(
    PlayerId PlayerId,
    EmailAddress Email,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record PlayerEnteredLobbyEvent(
    LobbyEntry LobbyEntry,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record PlayerSessionRevokedEvent(
    SessionId SessionId,
    PlayerId PlayerId,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;
