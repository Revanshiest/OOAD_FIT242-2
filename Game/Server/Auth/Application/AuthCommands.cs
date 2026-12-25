using GameServer.Auth.Domain;

namespace GameServer.Auth.Application;

public sealed record CreateAccountCommand(
    string RawPlayerId,
    string RawEmail,
    string RawPassword);

public sealed record LoginAccountCommand(
    string RawIdentifier,
    string RawPassword);

public sealed record ConfirmVerificationCodeCommand(
    VerificationChallengeId ChallengeId,
    string RawCode);

public sealed record EnterLobbyCommand(
    PlayerId PlayerId,
    EmailAddress Email,
    DateTimeOffset OccurredAtUtc);

public sealed record RevokeSessionCommand(string RawAccessToken);

public sealed record ValidateSessionCommand(string RawAccessToken);
