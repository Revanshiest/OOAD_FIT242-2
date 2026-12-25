using GameServer.Auth.Domain;

namespace Game.Tests.Server.Auth;

public class PlayerIdAndEmailAddressTests
{
    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("  Player_01-X  ", "player_01-x")]
    [InlineData("0player", "0player")]
    [InlineData("a1234567890123456789012345678901", "a1234567890123456789012345678901")]
    public void PlayerId_TryCreate_NormalizesAndAcceptsValidValues(string rawValue, string expectedNormalized)
    {
        AuthResult<PlayerId> result = PlayerId.TryCreate(rawValue);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedNormalized, result.Value.Value);
        Assert.Equal(expectedNormalized, result.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    [InlineData("_player")]
    [InlineData("-player")]
    [InlineData("player@mail")]
    [InlineData("player name")]
    [InlineData("a12345678901234567890123456789012")]
    public void PlayerId_TryCreate_RejectsInvalidValues(string? rawValue)
    {
        AuthResult<PlayerId> result = PlayerId.TryCreate(rawValue);

        Assert.True(result.IsFailure);
        Assert.Equal(AuthErrorCode.InvalidPlayerId, result.Failure.ErrorCode);
    }

    [Fact]
    public void PlayerId_Parse_ThrowsOnInvalidValue()
    {
        Assert.Throws<ArgumentException>(() => PlayerId.Parse("x"));
    }

    [Theory]
    [InlineData("user@example.com", "user@example.com")]
    [InlineData("  Player.One+tag@Sub.Domain.ORG  ", "player.one+tag@sub.domain.org")]
    public void EmailAddress_TryCreate_NormalizesAndAcceptsValidValues(string rawValue, string expectedNormalized)
    {
        AuthResult<EmailAddress> result = EmailAddress.TryCreate(rawValue);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedNormalized, result.Value.Value);
        Assert.Equal(expectedNormalized, result.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("missing-at.example.com")]
    [InlineData("two@@example.com")]
    [InlineData("user@localhost")]
    [InlineData(".user@example.com")]
    [InlineData("user.@example.com")]
    [InlineData("us..er@example.com")]
    [InlineData("user@-example.com")]
    [InlineData("user@example-.com")]
    [InlineData("user name@example.com")]
    public void EmailAddress_TryCreate_RejectsInvalidValues(string? rawValue)
    {
        AuthResult<EmailAddress> result = EmailAddress.TryCreate(rawValue);

        Assert.True(result.IsFailure);
        Assert.Equal(AuthErrorCode.InvalidEmail, result.Failure.ErrorCode);
    }

    [Fact]
    public void EmailAddress_TryCreate_EnforcesLocalAndTotalLengthLimits()
    {
        string validLocal = new('a', EmailAddress.MaximumLocalPartLength);
        string tooLongLocal = new('a', EmailAddress.MaximumLocalPartLength + 1);
        string tooLongDomain = new('d', EmailAddress.MaximumTotalLength);

        Assert.True(EmailAddress.TryCreate($"{validLocal}@example.com").IsSuccess);
        Assert.True(EmailAddress.TryCreate($"{tooLongLocal}@example.com").IsFailure);
        Assert.True(EmailAddress.TryCreate($"u@{tooLongDomain}.com").IsFailure);
    }

    [Fact]
    public void EmailAddress_Parse_ThrowsOnInvalidValue()
    {
        Assert.Throws<ArgumentException>(() => EmailAddress.Parse("invalid"));
    }
}
