using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public sealed record VerificationCodeEmailMessage(
    EmailAddress RecipientEmail,
    PlayerId PlayerId,
    string Code,
    AuthFlowType FlowType,
    DateTimeOffset ExpiresAtUtc);
