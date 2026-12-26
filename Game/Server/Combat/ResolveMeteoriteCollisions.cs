using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

internal sealed class ResolveMeteoriteCollisions(CombatFrame frame) : ICommand
{
    public void Execute()
    {
        var shipIds = frame.ShipIds;
        var meteoriteIds = frame.MeteoriteIds;
        var arenaWidth = frame.Width;
        var arenaHeight = frame.Height;
        Array.ForEach(shipIds
            .SelectMany(shipId => meteoriteIds.Select(meteoriteId => (shipId, meteoriteId)))
            .ToArray(), pair =>
            {
                IMutableGameItem ship = frame.Scope.GetItem(pair.shipId).RequireMutable();
                IReadOnlyGameItem meteorite = frame.Scope.GetItem(pair.meteoriteId);
                if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0) <= 0)
                {
                    return;
                }

                Vector shipPosition = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position);
                Vector meteoritePosition = CombatVectorMath.ReadVectorProperty(meteorite, GameItemProperty.Position);
                int shipRadius = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                int meteoriteRadius = CombatVectorMath.ReadIntProperty(meteorite, CombatItemProperties.Radius, 34);
                int minDistance = shipRadius + meteoriteRadius;

                if (CombatVectorMath.ComputeDistanceSquared(shipPosition, meteoritePosition) < minDistance * minDistance)
                {
                    int deltaX = shipPosition.Coordinates[0] - meteoritePosition.Coordinates[0];
                    int deltaY = shipPosition.Coordinates[1] - meteoritePosition.Coordinates[1];
                    double length = Math.Max(1.0, Math.Sqrt((double)deltaX * deltaX + (double)deltaY * deltaY));
                    int pushX = (int)Math.Round(deltaX / length * (minDistance + 4));
                    int pushY = (int)Math.Round(deltaY / length * (minDistance + 4));
                    Vector pushedPosition = CombatVectorMath.ClampToArena(
                        meteoritePosition + new Vector([pushX, pushY]),
                        arenaWidth,
                        arenaHeight,
                        shipRadius);
                    ship.SetProperty(GameItemProperty.Position, pushedPosition);
                    ship.SetProperty(CombatItemProperties.Thrust, 0);
                    ship.SetProperty(GameItemProperty.Speed, new Vector([0, 0]));
                }

            });
    }
}
