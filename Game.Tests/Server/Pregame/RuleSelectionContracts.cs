using GameServer.Auth.Application;
using GameServer.Auth.Pregame;
using GameServer.Pregame;

namespace Game.Tests.Server.Pregame;

public sealed class RuleSelectionContracts
{
    private readonly DefaultRuleCatalog _rules = new(new AuthDomainEventBus(), TimeProvider.System);
    private readonly GameRuleSetId _classic = new(DefaultRuleCatalog.ClassicDuelId);
    private readonly AuthenticatedPlayerContext _host = PregameTestHarness.CreatePlayerContext("captain");
    private const string Damage = DefaultRuleCatalog.ProjectileDamageRuleId;

    [Fact]
    public void PersonalSelectionDoesNotChangeOtherPlayersOrBasePreset()
    {
        var other = PregameTestHarness.CreatePlayerContext("guest");
        var selected = _rules.ApproveRuleForPlayer(new(_host, _classic, new(Damage, "client label", "40")));
        Assert.True(selected.IsSuccess);
        var frozen = _rules.BuildRuleSetForPlayer(_classic, _host.PlayerId);

        Assert.Equal(40, ReadDamage(frozen));
        Assert.Equal(20, ReadDamage(_rules.BuildEffectiveRuleSet(_classic)));
        Assert.Equal(20, ReadDamage(_rules.BuildRuleSetForPlayer(_classic, other.PlayerId)));
        Assert.DoesNotContain(frozen.Rules, rule => rule.Name == "client label");
        Assert.True(_rules.RemoveApprovedRuleForPlayer(_host, _classic, Damage).IsSuccess);
        Assert.Equal(20, ReadDamage(_rules.BuildRuleSetForPlayer(_classic, _host.PlayerId)));
        Assert.Equal(40, ReadDamage(frozen));
    }

    [Theory]
    [InlineData("unknown", "5")]
    [InlineData(Damage, "NaN")]
    [InlineData(Damage, "101")]
    [InlineData(Damage, "0")]
    [InlineData("bot-fallback", "sometimes")]
    public void BothPersonalAndLobbyRulesRejectUnsupportedInputs(string key, string value)
    {
        using PregameTestHarness harness = new();
        var lobby = harness.LobbyService.CreateLobby(_host, _classic)
            .Match(created => created, failure => throw new InvalidOperationException(failure.Message));
        GameRuleDefinition rule = new(key, "client label", value);

        Assert.True(_rules.ApproveRuleForPlayer(new(_host, _classic, rule)).IsFailure);
        Assert.True(harness.LobbyService.ApproveLobbyRule(_host, lobby.InviteCode, rule).IsFailure);
        Assert.Empty(_rules.GetReadModel(_host, _classic).Match(model => model.ApprovedRules, () => throw new InvalidOperationException()));
        Assert.Empty(harness.LobbyService.GetLobby(lobby.InviteCode).Match(current => current.EffectiveApprovedRules, () => throw new InvalidOperationException()));
    }

    private static int ReadDamage(GameRuleSet rules) => DefaultRuleCatalog.ReadIntRule(rules, Damage, 0);
}
