using GameServer.Auth.Domain;

namespace GameServer.Auth.Application;

public sealed record VerificationChallengeIssuedResult(
    VerificationChallengeId ChallengeId,
    PlayerId PlayerId,
    AuthFlowType FlowType,
    DateTimeOffset ExpiresAtUtc, int CodeLength);

public sealed record AuthenticationCompletedResult(
    IssuedPlayerSession Session,
    LobbyEntry LobbyEntry,
    AuthFlowType FlowType);

public sealed record LobbyStatusResult(
    PlayerId PlayerId,
    SessionId SessionId,
    DateTimeOffset EnteredAtUtc,
    DateTimeOffset SessionExpiresAtUtc,
    SessionLifecycleStatus Status);
