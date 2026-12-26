namespace GameServer.Auth.Domain;

public sealed record IssuedPlayerSession(
    SessionId SessionId,
    PlayerId PlayerId,
    string AccessToken,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc);
