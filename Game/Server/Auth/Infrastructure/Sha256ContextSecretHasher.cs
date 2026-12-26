using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class Sha256ContextSecretHasher : ISecretHasher
{
    private const string VerificationCodeDomainPrefix = "otp-v1";
    private const string SessionTokenDomainPrefix = "session-v1";
    private const string FieldSeparator = "|";

    public ImmutableArray<byte> HashVerificationCode(VerificationCodeHashContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string canonicalPayload = string.Join(
            FieldSeparator,
            [
                VerificationCodeDomainPrefix,
                context.ChallengeId.ToString(),
                context.PlayerId.Value,
                context.Code
            ]);

        return ComputeSha256(canonicalPayload);
    }

    public ImmutableArray<byte> HashSessionToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        string canonicalPayload = string.Join(
            FieldSeparator,
            [
                SessionTokenDomainPrefix,
                accessToken
            ]);

        return ComputeSha256(canonicalPayload);
    }

    public bool FixedTimeEquals(ReadOnlySpan<byte> leftHash, ReadOnlySpan<byte> rightHash) =>
        leftHash.Length > 0
        && rightHash.Length > 0
        && CryptographicOperations.FixedTimeEquals(leftHash, rightHash);

    private static ImmutableArray<byte> ComputeSha256(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload)).ToImmutableArray();
}
