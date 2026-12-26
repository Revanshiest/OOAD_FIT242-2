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
}
