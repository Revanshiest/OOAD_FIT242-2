using System.Globalization;
using GameServer.Auth.Domain;
using static GameServer.Auth.Infrastructure.AuthConfiguration;

namespace GameServer.Auth.Infrastructure;

public static class AuthEnvironment
{
    public const string SmtpHostEnvironmentVariable = "AUTH_SMTP_HOST";
    public const string SmtpPortEnvironmentVariable = "AUTH_SMTP_PORT";
    public const string SmtpSenderEnvironmentVariable = "AUTH_SMTP_SENDER";
    public const string SmtpTimeoutSecondsEnvironmentVariable = "AUTH_SMTP_TIMEOUT_SECONDS";
    public const string OtpLengthEnvironmentVariable = "AUTH_OTP_LENGTH";
    public const string OtpTimeToLiveSecondsEnvironmentVariable = "AUTH_OTP_TTL_SECONDS";
    public const string OtpMaximumAttemptsEnvironmentVariable = "AUTH_OTP_MAX_ATTEMPTS";
    public const string OtpCooldownSecondsEnvironmentVariable = "AUTH_OTP_COOLDOWN_SECONDS";
    public const string SessionTimeToLiveSecondsEnvironmentVariable = "AUTH_SESSION_TTL_SECONDS";
    public const string PasswordHashIterationsEnvironmentVariable = "AUTH_PASSWORD_HASH_ITERATIONS";
    public const string StoragePathEnvironmentVariable = "AUTH_STORAGE_PATH";

    public static AuthConfiguration Read() =>
        Read(Environment.GetEnvironmentVariable);

    public static AuthConfiguration Read(Func<string, string?> readEnvironmentVariable)
    {
        ArgumentNullException.ThrowIfNull(readEnvironmentVariable);

        string smtpHost = ReadStringOrDefault(readEnvironmentVariable, SmtpHostEnvironmentVariable, DefaultSmtpHost);
        int smtpPort = ReadIntOrDefault(readEnvironmentVariable, SmtpPortEnvironmentVariable, DefaultSmtpPort);
        string rawSender = ReadStringOrDefault(readEnvironmentVariable, SmtpSenderEnvironmentVariable, DefaultSenderAddress);
        int smtpTimeoutSeconds = ReadIntOrDefault(readEnvironmentVariable, SmtpTimeoutSecondsEnvironmentVariable, DefaultSmtpTimeoutSeconds);
        int otpLength = ReadIntOrDefault(readEnvironmentVariable, OtpLengthEnvironmentVariable, DefaultVerificationCodeLength);
        int otpTtlSeconds = ReadIntOrDefault(readEnvironmentVariable, OtpTimeToLiveSecondsEnvironmentVariable, DefaultVerificationCodeTimeToLiveSeconds);
        int maxAttempts = ReadIntOrDefault(readEnvironmentVariable, OtpMaximumAttemptsEnvironmentVariable, DefaultMaximumVerificationAttempts);
        int cooldownSeconds = ReadIntOrDefault(readEnvironmentVariable, OtpCooldownSecondsEnvironmentVariable, DefaultResendCooldownSeconds);
        int sessionTtlSeconds = ReadIntOrDefault(readEnvironmentVariable, SessionTimeToLiveSecondsEnvironmentVariable, DefaultSessionTimeToLiveSeconds);
        int passwordHashIterations = ReadIntOrDefault(readEnvironmentVariable, PasswordHashIterationsEnvironmentVariable, DefaultPasswordHashIterations);
        string storagePath = ReadStringOrDefault(readEnvironmentVariable, StoragePathEnvironmentVariable, DefaultStoragePath);

        return new AuthConfiguration
        {
            SmtpHost = smtpHost,
            SmtpPort = smtpPort,
            SenderAddress = EmailAddress.Parse(rawSender),
            SmtpTimeout = TimeSpan.FromSeconds(smtpTimeoutSeconds),
            VerificationCodeLength = otpLength,
            VerificationCodeTimeToLive = TimeSpan.FromSeconds(otpTtlSeconds),
            MaximumVerificationAttempts = maxAttempts,
            ResendCooldown = TimeSpan.FromSeconds(cooldownSeconds),
            SessionTimeToLive = TimeSpan.FromSeconds(sessionTtlSeconds),
            PasswordHashIterations = passwordHashIterations,
            StoragePath = storagePath
        }.Validate();
    }

    private static string ReadStringOrDefault(
        Func<string, string?> readEnvironmentVariable,
        string variableName,
        string fallbackValue)
    {
        string? rawValue = readEnvironmentVariable(variableName);
        return string.IsNullOrWhiteSpace(rawValue) ? fallbackValue : rawValue.Trim();
    }

    private static int ReadIntOrDefault(
        Func<string, string?> readEnvironmentVariable,
        string variableName,
        int fallbackValue)
    {
        string? rawValue = readEnvironmentVariable(variableName);
        return string.IsNullOrWhiteSpace(rawValue)
            ? fallbackValue
            : int.TryParse(rawValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedValue)
                ? parsedValue
                : throw new FormatException($"Environment variable '{variableName}' must be a valid 32-bit integer.");
    }
}
