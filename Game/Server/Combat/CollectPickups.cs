using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

internal sealed class CollectPickups(CombatFrame frame) : ICommand
{
    public void Execute()
    {
        var shipIds = frame.ShipIds;
        var pickupIds = frame.PickupIds;
        Array.ForEach(pickupIds.ToArray(), pickupId =>
        {
            if (!frame.Scope.Contains(pickupId))
            {
                return;
            }

            IReadOnlyGameItem pickup = frame.Scope.GetItem(pickupId);
            Vector pickupPosition = CombatVectorMath.ReadVectorProperty(pickup, GameItemProperty.Position);
            int pickupRadius = CombatVectorMath.ReadIntProperty(pickup, CombatItemProperties.Radius, 16);

            string? collectorShipId = shipIds.FirstOrDefault(shipId =>
            {
                IReadOnlyGameItem ship = frame.Scope.GetItem(shipId);
                if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0) <= 0)
                {
                    return false;
                }

                int combinedRadius = pickupRadius + CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                Vector shipPosition = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position);
                return CombatVectorMath.ComputeDistanceSquared(shipPosition, pickupPosition) <= combinedRadius * combinedRadius;
            });

            if (collectorShipId is not null)
            {
                IMutableGameItem collector = frame.Scope.GetItem(collectorShipId).RequireMutable();
                int maxHealth = CombatVectorMath.ReadIntProperty(collector, CombatItemProperties.MaxHealth, 100);
                int updatedHealth = Math.Min(maxHealth, CombatVectorMath.ReadIntProperty(collector, CombatItemProperties.Health, 0) + frame.HealAmount);
                int updatedScore = CombatVectorMath.ReadIntProperty(collector, CombatItemProperties.Score, 0) + 1;
                collector.SetProperty(CombatItemProperties.Health, updatedHealth);
                collector.SetProperty(CombatItemProperties.Score, updatedScore);
                frame.Scope.Unregister(pickupId);
            }

        });
    }
}
