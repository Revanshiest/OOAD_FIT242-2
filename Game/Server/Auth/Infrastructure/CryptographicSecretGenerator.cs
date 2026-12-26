using System.Security.Cryptography;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class CryptographicSecretGenerator : ISecureSecretGenerator
{
    private const int DecimalRadix = 10;
    private const int SessionTokenByteLength = 32;
    private const int InitialOffsetIndex = 0;
    private const char ZeroDigitCharacter = '0';

    public string GenerateNumericCode(int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, VerificationCodeFormat.MinimumCodeLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, VerificationCodeFormat.MaximumCodeLength);

        char[] digits = Enumerable
            .Range(InitialOffsetIndex, length)
            .Select(_ => (char)(ZeroDigitCharacter + RandomNumberGenerator.GetInt32(DecimalRadix)))
            .ToArray();

        return new string(digits);
    }

    public string GenerateSessionToken()
    {
        byte[] tokenBytes = RandomNumberGenerator.GetBytes(SessionTokenByteLength);
        return Convert.ToHexStringLower(tokenBytes);
    }
}
