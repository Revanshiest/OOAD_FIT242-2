using GameServer.Auth.Infrastructure;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

public class AuthConfigurationAndFormatTests
{
    [Fact]
    public void AuthConfiguration_Default_UsesMailpitDefaults()
    {
        AuthConfiguration configuration = AuthConfiguration.CreateDefault();

        Assert.Equal(AuthConfiguration.DefaultSmtpHost, configuration.SmtpHost);
        Assert.Equal(1025, configuration.SmtpPort);
        Assert.Equal(AuthConfiguration.DefaultVerificationCodeLength, configuration.VerificationCodeLength);
        Assert.Equal(TimeSpan.FromSeconds(AuthConfiguration.DefaultVerificationCodeTimeToLiveSeconds), configuration.VerificationCodeTimeToLive);
        Assert.Equal(AuthConfiguration.DefaultMaximumVerificationAttempts, configuration.MaximumVerificationAttempts);
        Assert.Equal(TimeSpan.FromSeconds(AuthConfiguration.DefaultResendCooldownSeconds), configuration.ResendCooldown);
        Assert.Equal(TimeSpan.FromSeconds(AuthConfiguration.DefaultSessionTimeToLiveSeconds), configuration.SessionTimeToLive);
        Assert.Equal(AuthConfiguration.DefaultPasswordHashIterations, configuration.PasswordHashIterations);
    }

    [Fact]
    public void AuthConfiguration_FromEnvironment_OverridesConfiguredValues()
    {
        Dictionary<string, string?> values = new(StringComparer.Ordinal)
        {
            [AuthConfiguration.SmtpHostEnvironmentVariable] = "mailpit.internal",
            [AuthConfiguration.SmtpPortEnvironmentVariable] = "2525",
            [AuthConfiguration.SmtpSenderEnvironmentVariable] = "auth@game.local",
            [AuthConfiguration.SmtpTimeoutSecondsEnvironmentVariable] = "12",
            [AuthConfiguration.OtpLengthEnvironmentVariable] = "8",
            [AuthConfiguration.OtpTimeToLiveSecondsEnvironmentVariable] = "180",
            [AuthConfiguration.OtpMaximumAttemptsEnvironmentVariable] = "3",
            [AuthConfiguration.OtpCooldownSecondsEnvironmentVariable] = "30",
            [AuthConfiguration.SessionTimeToLiveSecondsEnvironmentVariable] = "7200",
            [AuthConfiguration.PasswordHashIterationsEnvironmentVariable] = "120000"
        };

        AuthConfiguration configuration = AuthConfiguration.FromEnvironment(name => values.GetValueOrDefault(name));

        Assert.Equal("mailpit.internal", configuration.SmtpHost);
        Assert.Equal(2525, configuration.SmtpPort);
        Assert.Equal("auth@game.local", configuration.SenderAddress.Value);
        Assert.Equal(TimeSpan.FromSeconds(12), configuration.SmtpTimeout);
        Assert.Equal(8, configuration.VerificationCodeLength);
        Assert.Equal(TimeSpan.FromSeconds(180), configuration.VerificationCodeTimeToLive);
        Assert.Equal(3, configuration.MaximumVerificationAttempts);
        Assert.Equal(TimeSpan.FromSeconds(30), configuration.ResendCooldown);
        Assert.Equal(TimeSpan.FromSeconds(7200), configuration.SessionTimeToLive);
        Assert.Equal(120000, configuration.PasswordHashIterations);
    }

    [Fact]
    public void AuthConfiguration_FromEnvironment_RejectsNonIntegerPort()
    {
        Assert.Throws<FormatException>(() =>
            AuthConfiguration.FromEnvironment(name =>
                name == AuthConfiguration.SmtpPortEnvironmentVariable ? "not-a-port" : null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void AuthConfiguration_Validate_RejectsOutOfRangePort(int port)
    {
        AuthConfiguration invalid = AuthConfiguration.CreateDefault() with { SmtpPort = port };

        Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Validate());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(11)]
    public void AuthConfiguration_Validate_RejectsOutOfRangeCodeLength(int codeLength)
    {
        AuthConfiguration invalid = AuthConfiguration.CreateDefault() with { VerificationCodeLength = codeLength };

        Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Validate());
    }

    [Fact]
    public void AuthConfiguration_Validate_RejectsIterationsBelowMinimum()
    {
        AuthConfiguration invalid = AuthConfiguration.CreateDefault() with { PasswordHashIterations = PasswordHash.MinimumIterations - 1 };

        Assert.Throws<ArgumentOutOfRangeException>(() => invalid.Validate());
    }

    [Fact]
    public void VerificationCodeFormat_AcceptsExactDigitsAndRejectsMalformedCodes()
    {
        Assert.Equal("012345", VerificationCodeFormat.NormalizeAndValidate(" 012345 ", 6).Value);
        Assert.Equal(AuthErrorCode.InvalidVerificationCode, VerificationCodeFormat.NormalizeAndValidate("", 6).Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidVerificationCode, VerificationCodeFormat.NormalizeAndValidate("12345", 6).Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidVerificationCode, VerificationCodeFormat.NormalizeAndValidate("1234567", 6).Failure.ErrorCode);
        Assert.Equal(AuthErrorCode.InvalidVerificationCode, VerificationCodeFormat.NormalizeAndValidate("12345a", 6).Failure.ErrorCode);
    }

    public static TheoryData<AuthFlowType, string> VerificationPurposes => new()
    {
        { AuthFlowType.Registration, "operation=registration" },
        { AuthFlowType.Login, "operation=login" }
    };

    [Theory]
    [MemberData(nameof(VerificationPurposes))]
    public void VerificationEmailFormatter_FormatsStrictAcademicPlainTextMessage(
        AuthFlowType flowType,
        string expectedOperationLine)
    {
        VerificationCodeEmailMessage message = new(
            EmailAddress.Parse("player@example.com"),
            PlayerId.Parse("player_one"),
            "123456",
            flowType,
            new DateTimeOffset(2026, 12, 25, 18, 0, 0, TimeSpan.Zero));

        FormattedVerificationEmail formatted = VerificationEmailFormatter.Format(message);

        Assert.DoesNotContain("!", formatted.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain("!", formatted.PlainTextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("====", formatted.PlainTextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("----", formatted.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains(expectedOperationLine, formatted.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains("player_id=player_one", formatted.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains("verification_code=123456", formatted.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains("expires_at_utc=2026-12-25T18:00:00Z", formatted.PlainTextBody, StringComparison.Ordinal);
        Assert.Contains("usage=single_use", formatted.PlainTextBody, StringComparison.Ordinal);
    }
}
