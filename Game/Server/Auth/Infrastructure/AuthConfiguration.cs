using System.Globalization;

using GameServer.Auth.Domain;

namespace GameServer.Auth.Infrastructure;

public sealed record SmtpSettings(string Host, int Port, EmailAddress Sender, TimeSpan Timeout)
{
    public SmtpSettings Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Host);
        ArgumentOutOfRangeException.ThrowIfLessThan(Port, AuthConfiguration.MinimumPortNumber);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Port, AuthConfiguration.MaximumPortNumber);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Timeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Timeout, TimeSpan.FromMilliseconds(int.MaxValue));
        _ = EmailAddress.Parse(Sender.Value);
        return this;
    }
}

public sealed record AuthConfiguration
{
    public const string DefaultSmtpHost = "127.0.0.1";
    public const int DefaultSmtpPort = 1025;
    public const string DefaultSenderAddress = "no-reply@game-server.local";
    public const int DefaultSmtpTimeoutSeconds = 5;
    public const int DefaultVerificationCodeLength = 6;
    public const int DefaultVerificationCodeTimeToLiveSeconds = 300;
    public const int DefaultMaximumVerificationAttempts = 5;
    public const int DefaultResendCooldownSeconds = 60;
    public const int DefaultSessionTimeToLiveSeconds = 3600;
    public const int DefaultPasswordHashIterations = 600000;
    public const string DefaultStoragePath = "data/auth-state.db";
    public const int MinimumPortNumber = 1;
    public const int MaximumPortNumber = 65535;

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

    public string SmtpHost { get; init; } = DefaultSmtpHost;
    public int SmtpPort { get; init; } = DefaultSmtpPort;
    public EmailAddress SenderAddress { get; init; } = EmailAddress.Parse(DefaultSenderAddress);
    public TimeSpan SmtpTimeout { get; init; } = TimeSpan.FromSeconds(DefaultSmtpTimeoutSeconds);
    public int VerificationCodeLength { get; init; } = DefaultVerificationCodeLength;
    public TimeSpan VerificationCodeTimeToLive { get; init; } = TimeSpan.FromSeconds(DefaultVerificationCodeTimeToLiveSeconds);
    public int MaximumVerificationAttempts { get; init; } = DefaultMaximumVerificationAttempts;
    public TimeSpan ResendCooldown { get; init; } = TimeSpan.FromSeconds(DefaultResendCooldownSeconds);
    public TimeSpan SessionTimeToLive { get; init; } = TimeSpan.FromSeconds(DefaultSessionTimeToLiveSeconds);
    public int PasswordHashIterations { get; init; } = DefaultPasswordHashIterations;
    public string StoragePath { get; init; } = DefaultStoragePath;

    public static AuthConfiguration CreateDefault() => new AuthConfiguration().Validate();

    public static AuthConfiguration FromEnvironment() =>
        FromEnvironment(Environment.GetEnvironmentVariable);

    public static AuthConfiguration FromEnvironment(Func<string, string?> readEnvironmentVariable)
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

    public VerificationSettings Verification =>
        new(VerificationCodeLength, VerificationCodeTimeToLive, MaximumVerificationAttempts, ResendCooldown);

    public SmtpSettings Smtp => new(SmtpHost, SmtpPort, SenderAddress, SmtpTimeout);

    public AuthConfiguration ValidateAuthentication()
    {
        Verification.Validate();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(SessionTimeToLive, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(PasswordHashIterations, PasswordHash.MinimumIterations);
        return this;
    }

    public AuthConfiguration Validate()
    {
        Smtp.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(StoragePath);
        return ValidateAuthentication();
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
