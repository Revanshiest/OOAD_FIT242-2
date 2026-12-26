using System.Text.RegularExpressions;

namespace GameServer.Auth.Domain;

public readonly record struct PlayerId
{
    public const int MinimumLength = 3;
    public const int MaximumLength = 32;

    private static readonly Regex AllowedFormatPattern = new(
        "^[a-z0-9][a-z0-9_-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly AuthFailure InvalidPlayerIdFailure = AuthFailure.Create(
        AuthErrorCode.InvalidPlayerId,
        $"Player identifier must be {MinimumLength} to {MaximumLength} characters containing lowercase ASCII letters, digits, underscores, or hyphens, starting with an alphanumeric character.");

    public string Value { get; }

    private PlayerId(string normalizedValue)
    {
        Value = normalizedValue;
    }

    public static AuthResult<PlayerId> TryCreate(string? rawValue)
    {
        string normalizedValue = Normalize(rawValue);
        bool isValidLength = normalizedValue.Length >= MinimumLength && normalizedValue.Length <= MaximumLength;
        bool matchesFormat = isValidLength && AllowedFormatPattern.IsMatch(normalizedValue);

        return matchesFormat
            ? AuthResult<PlayerId>.Success(new PlayerId(normalizedValue))
            : AuthResult<PlayerId>.Fail(InvalidPlayerIdFailure);
    }

    public static PlayerId Parse(string rawValue) =>
        TryCreate(rawValue).Match(
            playerId => playerId,
            failure => throw new ArgumentException(failure.Message, nameof(rawValue)));

    public override string ToString() => Value ?? string.Empty;

    private static string Normalize(string? rawValue) =>
        (rawValue ?? string.Empty).Trim().ToLowerInvariant();
}
