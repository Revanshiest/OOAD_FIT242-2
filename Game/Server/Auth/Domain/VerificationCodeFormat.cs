namespace GameServer.Auth.Domain;

public static class VerificationCodeFormat
{
    public const int MinimumCodeLength = 4;
    public const int MaximumCodeLength = 10;

    public static AuthResult<string> NormalizeAndValidate(string? rawCode, int expectedLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(expectedLength, MinimumCodeLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(expectedLength, MaximumCodeLength);

        string normalizedCode = (rawCode ?? string.Empty).Trim();
        bool isValid = normalizedCode.Length == expectedLength && normalizedCode.All(char.IsAsciiDigit);

        return isValid
            ? AuthResult<string>.Success(normalizedCode)
            : AuthResult<string>.Fail(
                AuthErrorCode.InvalidVerificationCode,
                $"Verification code must consist of exactly {expectedLength} ASCII digits.");
    }
}
