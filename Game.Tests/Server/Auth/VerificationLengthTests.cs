using System.Text.Json;
using GameServer.Endpoint;

namespace Game.Tests.Server.Auth;

public sealed class VerificationLengthTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(10)]
    public async Task RegistrationReportsRequiredLengthWithoutDisclosingCode(int length)
    {
        var harness = AuthTestFixture.CreateHarness(
            AuthTestFixture.CreateFastTestConfiguration() with { VerificationCodeLength = length });
        AuthHttpRouteHandler handler = new(harness.Module.AuthService);
        var response = await handler.HandleAsync(new("POST", "/auth/register", null,
            """{"playerId":"tester","email":"tester@example.net","password":"StrongPassword123"}"""), default);
        using var document = JsonDocument.Parse(response.JsonBody);

        Assert.Equal(length, document.RootElement.GetProperty("codeLength").GetInt32());
        Assert.False(document.RootElement.TryGetProperty("code", out _));
    }
}
