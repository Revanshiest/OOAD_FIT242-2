using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

public sealed class InitializeMatchCommand(IScope scope, MatchInitializationPayload payload) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly MatchInitializationPayload _payload = payload ?? throw new ArgumentNullException(nameof(payload));

    public void Execute()
    {
        if (_scope.Contains(CombatItemProperties.MatchMetaItemId))
        {
            return;
        }

        RegisterMatchMeta();
        Array.ForEach(_payload.Ships.ToArray(), SpawnShip);
        Array.ForEach(_payload.Meteorites.ToArray(), SpawnMeteorite);
    }

    private void RegisterMatchMeta()
    {
        GameItem meta = new();
        meta.SetProperty(GameItemProperty.DomainType, CombatItemProperties.MatchMetaType);
        meta.SetProperty(CombatItemProperties.MatchStatus, "Active");
        meta.SetProperty(CombatItemProperties.MatchTick, 0);
        meta.SetProperty(CombatItemProperties.MaxTicks, _payload.Parameters.MaxTicks);
        meta.SetProperty(CombatItemProperties.ArenaWidth, _payload.Parameters.ArenaWidth);
        meta.SetProperty(CombatItemProperties.ArenaHeight, _payload.Parameters.ArenaHeight);
        meta.SetProperty(CombatItemProperties.WinnerPlayerId, string.Empty);
        meta.SetProperty(CombatItemProperties.CompletionReason, string.Empty);
        meta.SetProperty(
            CombatItemProperties.ParticipantIds,
            string.Join(",", _payload.Ships.Select(ship => ship.OwnerPlayerId)));
        meta.SetProperty(CombatItemProperties.NextProjectileSequence, 1);
        meta.SetProperty(CombatItemProperties.ProjectileDamageConfig, _payload.Parameters.ProjectileDamage);
        meta.SetProperty(CombatItemProperties.ProjectileSpeedConfig, _payload.Parameters.ProjectileSpeed);
        meta.SetProperty(CombatItemProperties.ProjectileLifetimeConfig, _payload.Parameters.ProjectileLifetimeTicks);
        meta.SetProperty(CombatItemProperties.FireCooldownConfig, _payload.Parameters.FireCooldownTicks);
        meta.SetProperty(CombatItemProperties.ShipMaxSpeedConfig, _payload.Parameters.ShipMaxSpeed);
        Array.ForEach(_payload.Rules.ToArray(), rule => meta.SetProperty(CombatItemProperties.RuleKey(rule.RuleId), rule.Value));
        _scope.Register(CombatItemProperties.MatchMetaItemId, meta);
    }

    private void SpawnShip(ShipSpawnSpec shipSpec)
    {
        GameItemCreationSpecification specification = new(
            shipSpec.ShipId,
            CombatItemProperties.ShipType,
            new Vector([shipSpec.PositionX, shipSpec.PositionY]),
            new Vector([0, 0]),
            shipSpec.OwnerPlayerId);
        new CreateGameItemPipeline(_scope, specification).Build().Execute();

        IMutableGameItem ship = _scope.GetItem(shipSpec.ShipId).RequireMutable();
        ship.SetProperty(CombatItemProperties.AngleDegrees, CombatVectorMath.NormalizeDegrees(shipSpec.AngleDegrees));
        ship.SetProperty(CombatItemProperties.Direction, CombatVectorMath.DegreesToDirectionEighth(shipSpec.AngleDegrees));
        ship.SetProperty(CombatItemProperties.Thrust, 0);
        ship.SetProperty(CombatItemProperties.Health, shipSpec.MaxHealth);
        ship.SetProperty(CombatItemProperties.MaxHealth, shipSpec.MaxHealth);
        ship.SetProperty(CombatItemProperties.CooldownTicks, 0);
        ship.SetProperty(CombatItemProperties.Radius, shipSpec.Radius);
        ship.SetProperty(CombatItemProperties.Score, 0);
        ship.SetProperty(CombatItemProperties.TeamId, shipSpec.TeamId);
        ship.SetProperty(CombatItemProperties.IsBot, shipSpec.IsBot);
        ship.SetProperty(CombatItemProperties.FiringFlashTicks, 0);
        ship.SetProperty(CombatItemProperties.HitFlashTicks, 0);
    }

    private void SpawnMeteorite(MeteoriteSpawnSpec meteoriteSpec)
    {
        GameItemCreationSpecification specification = new(
            meteoriteSpec.ItemId,
            CombatItemProperties.MeteoriteType,
            new Vector([meteoriteSpec.PositionX, meteoriteSpec.PositionY]),
            new Vector([0, 0]));
        new CreateGameItemPipeline(_scope, specification).Build().Execute();

        IMutableGameItem meteorite = _scope.GetItem(meteoriteSpec.ItemId).RequireMutable();
        meteorite.SetProperty(CombatItemProperties.Radius, meteoriteSpec.Radius);
    }
}
