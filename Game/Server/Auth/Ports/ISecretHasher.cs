using System.Collections.Immutable;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Ports;

public sealed record VerificationCodeHashContext(
    VerificationChallengeId ChallengeId,
    PlayerId PlayerId,
    string Code);

public interface ISecretHasher
{
    ImmutableArray<byte> HashVerificationCode(VerificationCodeHashContext context);
    ImmutableArray<byte> HashSessionToken(string accessToken);
    bool FixedTimeEquals(ReadOnlySpan<byte> leftHash, ReadOnlySpan<byte> rightHash);
}
