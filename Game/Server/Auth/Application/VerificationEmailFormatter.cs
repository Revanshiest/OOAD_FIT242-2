using System.Collections.Frozen;
using System.Globalization;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed record FormattedVerificationEmail(string Subject, string PlainTextBody);

public static class VerificationEmailFormatter
{
    private const string UtcTimestampFormat = "yyyy-MM-ddTHH:mm:ssZ";

    private static readonly FrozenDictionary<AuthFlowType, string> SubjectsByFlow =
        new Dictionary<AuthFlowType, string>
        {
            [AuthFlowType.Registration] = "Account registration verification code",
            [AuthFlowType.Login] = "Account login verification code"
        }.ToFrozenDictionary();

    private static readonly FrozenDictionary<AuthFlowType, string> OperationsByFlow =
        new Dictionary<AuthFlowType, string>
        {
            [AuthFlowType.Registration] = "registration",
            [AuthFlowType.Login] = "login"
        }.ToFrozenDictionary();

    public static FormattedVerificationEmail Format(VerificationCodeEmailMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        string subject = SubjectsByFlow.GetValueOrDefault(message.FlowType)
            ?? throw new ArgumentOutOfRangeException(nameof(message), message.FlowType, "Unsupported authentication flow type.");
        string operationName = OperationsByFlow.GetValueOrDefault(message.FlowType)
            ?? throw new ArgumentOutOfRangeException(nameof(message), message.FlowType, "Unsupported authentication flow type.");
        string expiresAtFormatted = message.ExpiresAtUtc.ToUniversalTime().ToString(UtcTimestampFormat, CultureInfo.InvariantCulture);

        string body = string.Join(
            Environment.NewLine,
            [
                $"operation={operationName}",
                $"player_id={message.PlayerId.Value}",
                $"verification_code={message.Code}",
                $"expires_at_utc={expiresAtFormatted}",
                "usage=single_use"
            ]);

        return new FormattedVerificationEmail(subject, body);
    }
}
