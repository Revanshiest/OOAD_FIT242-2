namespace GameServer.Auth.Domain;

public readonly record struct PlayerPassword
{
    public const int MinimumLength = 8;
    public const int MaximumLength = 128;

    private static readonly AuthFailure InvalidPasswordFailure = AuthFailure.Create(
        AuthErrorCode.InvalidPassword,
        $"Password must be {MinimumLength} to {MaximumLength} characters and must not consist solely of whitespace.");

    public string Value { get; }

    private PlayerPassword(string value)
    {
        Value = value;
    }

    public static AuthResult<PlayerPassword> TryCreate(string? rawValue)
    {
        string candidate = rawValue ?? string.Empty;
        bool isValid = !string.IsNullOrWhiteSpace(candidate)
            && candidate.Length >= MinimumLength
            && candidate.Length <= MaximumLength;

        return isValid
            ? AuthResult<PlayerPassword>.Success(new PlayerPassword(candidate))
            : AuthResult<PlayerPassword>.Fail(InvalidPasswordFailure);
    }

    public override string ToString() => "[REDACTED]";
}
