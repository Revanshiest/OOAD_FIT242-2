using GameServer.Pregame;

namespace Game.Tests.Server.Pregame;

public sealed class JsonRuleContracts
{
    private readonly MatchmakingConfiguration _defaults = MatchmakingConfiguration.CreateDefault();

    [Fact]
    public void PresetsUseRegisteredSettingsAndInheritUnspecifiedValues()
    {
        var book = DuelBalance.Parse(_defaults, """
            {"version":"test.1","presets":{"custom":{"ship-health":99,"bot-fallback":false},"base":{}}}
            """);
        var custom = book.Presets.First();
        Assert.Equal("custom", custom.RuleSetId.Value);
        Assert.Equal("test.1", custom.Version);
        Assert.Equal(99, DefaultRuleCatalog.ReadIntRule(custom, "ship-health", 0));
        Assert.Equal("false", custom.Rules.Single(rule => rule.RuleId == "bot-fallback").Value);
        Assert.Equal(_defaults.ShipMaxHealth, DefaultRuleCatalog.ReadIntRule(book.Presets.Last(), "ship-health", 0));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"version":"v","presets":{}}""")]
    [InlineData("""{"version":"v","presets":{"a":{"bogus":1}}}""")]
    [InlineData("""{"version":"v","presets":{"a":{"ship-health":99999}}}""")]
    [InlineData("""{"version":"v","presets":{"a":{},"a":{}}}""")]
    [InlineData("""{"version":"v","presets":{"a":{"max-ticks":61,"MAX-TICKS":62}}}""")]
    [InlineData("""{"version":"v","presets":{"a":{"bot-fallback":null}}}""")]
    public void InvalidBookIsRejectedBeforeServingRequests(string json)
    {
        Assert.Throws<InvalidDataException>(() => DuelBalance.Parse(_defaults, json));
    }
}
