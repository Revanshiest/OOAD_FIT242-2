using System.Net;
using System.Text.Json;
using GameServer.Endpoint;
using GameServer.Pregame;

namespace Game.Tests.Server.Pregame;

public sealed class RuleImportTests
{
    [Fact]
    public async Task RejectedImportPreservesAllPreviousValuesAndEmptyObjectResetsThem()
    {
        using PregameTestHarness harness = new();
        var (player, token) = await harness.RegisterAndAuthenticateAsync("tester", "tester@example.com");
        Task<AuthHttpResponse> Replace(string values) => harness.PregameHttpHandler.HandleAsync(
            new("POST", "/rules/replace", $"Bearer {token}", $$"""{"ruleSetId":"classic-duel","rules":{{values}}}"""), default);
        int Damage() => DefaultRuleCatalog.ReadIntRule(
            harness.RuleCatalog.BuildRuleSetForPlayer(new("classic-duel"), player.PlayerId), "projectile-damage", 0);

        Assert.Equal(HttpStatusCode.OK, (await Replace("""{"projectile-damage":40,"bot-fallback":false}""")).StatusCode);
        Assert.Equal(40, Damage());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Replace("""{"projectile-damage":45,"invalid":22}""")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Replace("""{"ship-health":99,"SHIP-HEALTH":77}""")).StatusCode);
        Assert.Equal(40, Damage());
        Assert.Equal(HttpStatusCode.OK, (await Replace("{}")).StatusCode);
        Assert.Equal(20, Damage());
    }

    [Fact]
    public async Task OnlyHostCanReplaceLobbySelectionAndPersonalRulesAreUnaffected()
    {
        using PregameTestHarness harness = new();
        var (host, token) = await harness.RegisterAndAuthenticateAsync("host_pilot", "h@example.com");
        var (_, guest) = await harness.RegisterAndAuthenticateAsync("guest_pilot", "g@example.com");
        var lobby = harness.LobbyService.CreateLobby(host, new("classic-duel")).Match(value => value,
            error => throw new InvalidOperationException(error.Message));
        var body = JsonSerializer.Serialize(new { inviteCode = lobby.InviteCode, rules = new Dictionary<string, int> { ["ship-health"] = 222 } });
        Task<AuthHttpResponse> Replace(string key) => harness.PregameHttpHandler.HandleAsync(
            new("POST", "/rules/replace", $"Bearer {key}", body), default);

        Assert.Equal(HttpStatusCode.Forbidden, (await Replace(guest)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Replace(token)).StatusCode);
        var selected = harness.LobbyService.GetLobby(lobby.InviteCode).GetValueOrDefault(lobby);
        Assert.Equal("222", Assert.Single(selected.EffectiveApprovedRules).Value);
        Assert.Equal(100, DefaultRuleCatalog.ReadIntRule(
            harness.RuleCatalog.BuildRuleSetForPlayer(lobby.RuleSetId, host.PlayerId), "ship-health", 0));
    }
}
