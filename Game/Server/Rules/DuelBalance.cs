using System.Globalization;
using GameServer.Auth.Pregame;
using static GameServer.Pregame.DefaultRuleCatalog;

namespace GameServer.Pregame;

public static class DuelBalance
{
    public static RuleBook Create(MatchmakingConfiguration defaults) =>
        new("duel.v1", Settings(defaults), Presets());

    private static RuleSetting[] Settings(MatchmakingConfiguration defaults) =>
    [
        RuleSetting.Number(Initial(ArenaWidthRuleId, "Ширина арены", defaults.ArenaWidth), new(600, 2400)),
        RuleSetting.Number(Initial(ArenaHeightRuleId, "Высота арены", defaults.ArenaHeight), new(400, 1600)),
        RuleSetting.Number(Initial(ShipHealthRuleId, "Прочность корабля", defaults.ShipMaxHealth), new(20, 500), "160"),
        RuleSetting.Number(Initial(MeteoriteCountRuleId, "Число метеоритов", defaults.DefaultMeteoriteCount), new(0, 16), "10"),
        RuleSetting.Number(Initial(MaxTicksRuleId, "Предельное число шагов", defaults.DefaultMaxTicks), new(60, 10000)),
        RuleSetting.Number(Initial(ProjectileDamageRuleId, "Урон торпеды", defaults.ProjectileDamage), new(5, 100), "35"),
        RuleSetting.Number(Initial(FireCooldownRuleId, "Перезарядка в шагах", defaults.FireCooldownTicks), new(1, 30), "2"),
        RuleSetting.Number(Initial(ShipMaxSpeedRuleId, "Максимальная скорость", defaults.ShipMaxSpeed), new(4, 40), "22"),
        new(new(BotFallbackRuleId, "Подбор бота по тайм-ауту", "true"),
            value => bool.TryParse(value, out var enabled) ? enabled.ToString().ToLowerInvariant() : null, Suggested: "true")
    ];

    private static GameRuleDefinition Initial(string id, string name, int value) =>
        new(id, name, value.ToString(CultureInfo.InvariantCulture));

    private static RulePreset[] Presets() =>
    [
        new(ClassicDuelId, new Dictionary<string, string>()),
        new(RapidSkirmishId, new Dictionary<string, string>
        {
            [ArenaWidthRuleId] = "1000", [ArenaHeightRuleId] = "680", [ShipHealthRuleId] = "60",
            [MeteoriteCountRuleId] = "2", [MaxTicksRuleId] = "1200", [ProjectileDamageRuleId] = "25",
            [FireCooldownRuleId] = "3", [ShipMaxSpeedRuleId] = "20"
        }),
        new(AsteroidGauntletId, new Dictionary<string, string>
        {
            [ArenaWidthRuleId] = "1400", [ArenaHeightRuleId] = "900", [ShipHealthRuleId] = "120",
            [MeteoriteCountRuleId] = "8", [MaxTicksRuleId] = "2400", [ShipMaxSpeedRuleId] = "15"
        })
    ];
}
