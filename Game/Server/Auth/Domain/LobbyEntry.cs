namespace GameServer.Auth.Domain;

public sealed record LobbyEntry(
    PlayerId PlayerId,
    SessionId SessionId,
    DateTimeOffset EnteredAtUtc,
    DateTimeOffset SessionExpiresAtUtc);
