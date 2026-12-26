using System.Globalization;
using GameServer.Auth.Pregame;
using static GameServer.Pregame.DefaultRuleCatalog;

namespace GameServer.Pregame;

public static class DuelBalance
{
    public static RuleBook Create(MatchmakingConfiguration defaults)
    {
        using var stream = typeof(DuelBalance).Assembly.GetManifestResourceStream("Game.Rules.duel.json")
            ?? throw new InvalidDataException("Missing default rule configuration.");
        using StreamReader reader = new(stream);
        return Parse(defaults, reader.ReadToEnd());
    }

    public static RuleBook Parse(MatchmakingConfiguration defaults, string json) =>
        RuleJson.Load(json, Settings(defaults));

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
}
