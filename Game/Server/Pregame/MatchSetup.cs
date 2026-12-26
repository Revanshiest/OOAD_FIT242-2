using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Combat;

namespace GameServer.Pregame;

internal sealed class MatchSetup(MatchmakingConfiguration configuration, MatchMode mode)
{
    public ImmutableArray<MatchParticipant> CreateParticipants(ImmutableArray<AuthenticatedPlayerContext> players,
        ImmutableArray<PlayerId> bots)
    {
        var participants = players.Select((player, index) =>
            new MatchParticipant(player.PlayerId, $"ship-{index + 1}", bots.Contains(player.PlayerId))).ToImmutableArray();
        return participants.Select((player, index) =>
            player with { TeamId = mode.AssignTeam(participants, index) }).ToImmutableArray();
    }

    public MatchInitializationPayload CreatePayload(MatchId id, ImmutableArray<MatchParticipant> players, GameRuleSet rules)
    {
        var parameters = BuildParameters(rules);
        Formation formation = new(players, parameters);
        var health = DefaultRuleCatalog.ReadIntRule(rules, DefaultRuleCatalog.ShipHealthRuleId, configuration.ShipMaxHealth);
        var ships = players.Select((player, index) =>
        {
            var point = mode.Position(formation, index);
            return new ShipSpawnSpec(player.ShipId, player.PlayerId.Value, point.X, point.Y, point.Heading,
                health, parameters.ShipCollisionRadius, player.IsBot, player.TeamId);
        }).ToImmutableArray();
        var count = DefaultRuleCatalog.ReadIntRule(rules, DefaultRuleCatalog.MeteoriteCountRuleId, configuration.DefaultMeteoriteCount);
        return new(id, parameters, ships, BuildMeteorites(count, parameters)) { Rules = rules.Rules };
    }

    private MatchCombatParameters BuildParameters(GameRuleSet ruleSet) =>
        new(
            ArenaWidth: DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ArenaWidthRuleId, configuration.ArenaWidth),
            ArenaHeight: DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ArenaHeightRuleId, configuration.ArenaHeight),
            MaxTicks: DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.MaxTicksRuleId, configuration.DefaultMaxTicks),
            ShipMaxSpeed: DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ShipMaxSpeedRuleId, configuration.ShipMaxSpeed),
            ShipAccelerationStep: configuration.ShipAccelerationStep,
            ShipTurnRateDegrees: configuration.ShipTurnRateDegrees,
            ProjectileSpeed: configuration.ProjectileSpeed,
            ProjectileDamage: DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.ProjectileDamageRuleId, configuration.ProjectileDamage),
            ProjectileLifetimeTicks: configuration.ProjectileLifetimeTicks,
            FireCooldownTicks: DefaultRuleCatalog.ReadIntRule(ruleSet, DefaultRuleCatalog.FireCooldownRuleId, configuration.FireCooldownTicks),
            ShipCollisionRadius: configuration.ShipCollisionRadius,
            ProjectileCollisionRadius: configuration.ProjectileCollisionRadius,
            PickupSpawnIntervalTicks: configuration.PickupSpawnIntervalTicks,
            PickupHealAmount: configuration.PickupHealAmount);

    private ImmutableArray<MeteoriteSpawnSpec> BuildMeteorites(int count, MatchCombatParameters parameters)
    {
        int centerX = parameters.ArenaWidth / 2;
        int centerY = parameters.ArenaHeight / 2;
        int radiusX = Math.Max(120, parameters.ArenaWidth / 4);
        int radiusY = Math.Max(90, parameters.ArenaHeight / 4);
        return Enumerable.Range(0, count)
            .Select(index =>
            {
                double angleRadians = (2.0 * Math.PI * index / Math.Max(1, count)) + (Math.PI / 4.0);
                int positionX = centerX + (int)Math.Round(Math.Cos(angleRadians) * radiusX * (index % 2 == 0 ? 0.65 : 1.0));
                int positionY = centerY + (int)Math.Round(Math.Sin(angleRadians) * radiusY);
                return new MeteoriteSpawnSpec(
                    $"meteorite-{index + 1}",
                    positionX,
                    positionY,
                    configuration.MeteoriteCollisionRadius);
            })
            .ToImmutableArray();
    }
}
