using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

internal sealed class AdvanceTorpedoes(CombatFrame frame) : ICommand
{
    public void Execute()
    {
        var torpedoIds = frame.TorpedoIds;
        var shipIds = frame.ShipIds;
        var meteoriteIds = frame.MeteoriteIds;
        var arenaWidth = frame.Width;
        var arenaHeight = frame.Height;
        Array.ForEach(torpedoIds.ToArray(), torpedoId =>
        {
            if (!frame.Scope.Contains(torpedoId))
            {
                return;
            }

            IMutableGameItem torpedo = frame.Scope.GetItem(torpedoId).RequireMutable();
            Vector nextPosition = CombatVectorMath.ReadVectorProperty(torpedo, GameItemProperty.Position)
                + CombatVectorMath.ReadVectorProperty(torpedo, GameItemProperty.Speed);
            int remainingLifetime = CombatVectorMath.ReadIntProperty(torpedo, CombatItemProperties.RemainingLifetimeTicks, 0) - 1;
            bool outOfBounds = nextPosition.Coordinates[0] < 0
                || nextPosition.Coordinates[1] < 0
                || nextPosition.Coordinates[0] > arenaWidth
                || nextPosition.Coordinates[1] > arenaHeight;

            if (remainingLifetime <= 0 || outOfBounds)
            {
                frame.Scope.Unregister(torpedoId);
                return;
            }

            torpedo.SetProperty(GameItemProperty.Position, nextPosition);
            torpedo.SetProperty(CombatItemProperties.RemainingLifetimeTicks, remainingLifetime);

            int torpedoRadius = CombatVectorMath.ReadIntProperty(torpedo, CombatItemProperties.Radius, 8);
            bool hitMeteorite = meteoriteIds.Any(meteoriteId =>
            {
                IReadOnlyGameItem meteorite = frame.Scope.GetItem(meteoriteId);
                int combinedRadius = torpedoRadius + CombatVectorMath.ReadIntProperty(meteorite, CombatItemProperties.Radius, 34);
                return CombatVectorMath.ComputeDistanceSquared(
                    nextPosition,
                    CombatVectorMath.ReadVectorProperty(meteorite, GameItemProperty.Position)) <= combinedRadius * combinedRadius;
            });

            if (hitMeteorite)
            {
                frame.Scope.Unregister(torpedoId);
                return;
            }

            string torpedoOwner = CombatVectorMath.ReadStringProperty(torpedo, GameItemProperty.Owner, string.Empty);
            string? hitShipId = shipIds.FirstOrDefault(shipId =>
            {
                IReadOnlyGameItem ship = frame.Scope.GetItem(shipId);
                if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0) <= 0)
                {
                    return false;
                }

                string shipOwner = CombatVectorMath.ReadStringProperty(ship, GameItemProperty.Owner, string.Empty);
                if (!string.IsNullOrEmpty(torpedoOwner) && string.Equals(torpedoOwner, shipOwner, StringComparison.Ordinal))
                {
                    return false;
                }

                int combinedRadius = torpedoRadius + CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                return CombatVectorMath.ComputeDistanceSquared(
                    nextPosition,
                    CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position)) <= combinedRadius * combinedRadius;
            });

            if (hitShipId is not null)
            {
                int damage = CombatVectorMath.ReadIntProperty(torpedo, CombatItemProperties.Damage, 20);
                IMutableGameItem hitShip = frame.Scope.GetItem(hitShipId).RequireMutable();
                int updatedHealth = Math.Max(0, CombatVectorMath.ReadIntProperty(hitShip, CombatItemProperties.Health, 0) - damage);
                hitShip.SetProperty(CombatItemProperties.Health, updatedHealth);
                hitShip.SetProperty(CombatItemProperties.HitFlashTicks, 5);
                AwardHitScore(shipIds, torpedoOwner, updatedHealth == 0 ? 3 : 1);
                frame.Scope.Unregister(torpedoId);
            }

        });
    }

    private void AwardHitScore(ImmutableArray<string> shipIds, string shooterOwner, int points)
    {
        if (string.IsNullOrWhiteSpace(shooterOwner))
        {
            return;
        }

        string? shooterShipId = shipIds.FirstOrDefault(shipId =>
            string.Equals(
                CombatVectorMath.ReadStringProperty(frame.Scope.GetItem(shipId), GameItemProperty.Owner, string.Empty),
                shooterOwner,
                StringComparison.Ordinal));
        if (shooterShipId is not null)
        {
            IMutableGameItem shooter = frame.Scope.GetItem(shooterShipId).RequireMutable();
            shooter.SetProperty(
                CombatItemProperties.Score,
                CombatVectorMath.ReadIntProperty(shooter, CombatItemProperties.Score, 0) + points);
        }
    }
}
