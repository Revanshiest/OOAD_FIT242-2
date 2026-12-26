using System.Net.Mail;
using System.Text.RegularExpressions;

namespace GameServer.Auth.Domain;

public readonly record struct EmailAddress
{
    public const int MaximumTotalLength = 254;
    public const int MaximumLocalPartLength = 64;
    private const char AddressSeparator = '@';
    private const char DomainLabelSeparator = '.';
    private const int ExpectedPartCount = 2;
    private const int MinimumDomainPartLength = 2;

    private static readonly Regex AllowedEmailPattern = new(
        "^[a-z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-z0-9-]+(\\.[a-z0-9-]+)+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly AuthFailure InvalidEmailFailure = AuthFailure.Create(
        AuthErrorCode.InvalidEmail,
        $"Email address must be a valid RFC-compliant address up to {MaximumTotalLength} characters.");

    public string Value { get; }

    private EmailAddress(string normalizedValue)
    {
        Value = normalizedValue;
    }

    public static AuthResult<EmailAddress> TryCreate(string? rawValue)
    {
        string normalizedValue = (rawValue ?? string.Empty).Trim().ToLowerInvariant();
        bool isValid = IsWithinLengthLimit(normalizedValue)
            && AllowedEmailPattern.IsMatch(normalizedValue)
            && HasValidStructure(normalizedValue)
            && MailAddress.TryCreate(normalizedValue, out MailAddress? parsedAddress)
            && string.Equals(parsedAddress.Address, normalizedValue, StringComparison.Ordinal);

        return isValid
            ? AuthResult<EmailAddress>.Success(new EmailAddress(normalizedValue))
            : AuthResult<EmailAddress>.Fail(InvalidEmailFailure);
    }

    public static EmailAddress Parse(string rawValue) =>
        TryCreate(rawValue).Match(
            emailAddress => emailAddress,
            failure => throw new ArgumentException(failure.Message, nameof(rawValue)));

    public override string ToString() => Value ?? string.Empty;

    private static bool IsWithinLengthLimit(string candidate) =>
        candidate.Length > 0 && candidate.Length <= MaximumTotalLength;

    private static bool HasValidStructure(string candidate)
    {
        string[] addressParts = candidate.Split(AddressSeparator);
        return addressParts.Length == ExpectedPartCount
            && IsValidLocalPart(addressParts[0])
            && IsValidDomainPart(addressParts[1]);
    }

    private static bool IsValidLocalPart(string localPart) =>
        localPart.Length > 0
        && localPart.Length <= MaximumLocalPartLength
        && !localPart.StartsWith(DomainLabelSeparator)
        && !localPart.EndsWith(DomainLabelSeparator)
        && !localPart.Contains("..", StringComparison.Ordinal);

    private static bool IsValidDomainPart(string domainPart)
    {
        string[] labels = domainPart.Split(DomainLabelSeparator);
        return labels.Length >= MinimumDomainPartLength
            && labels.All(label =>
                label.Length > 0
                && !label.StartsWith('-')
                && !label.EndsWith('-'));
    }
}
