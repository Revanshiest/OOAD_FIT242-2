using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

internal sealed class AdvanceShips(CombatFrame frame) : ICommand
{
    public void Execute()
    {
        var shipIds = frame.ShipIds;
        var arenaWidth = frame.Width;
        var arenaHeight = frame.Height;
        Array.ForEach(shipIds.ToArray(), shipId =>
        {
            IMutableGameItem ship = frame.Scope.GetItem(shipId).RequireMutable();
            int health = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0);
            int cooldown = Math.Max(0, CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.CooldownTicks, 0) - 1);
            int firingFlash = Math.Max(0, CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.FiringFlashTicks, 0) - 1);
            int hitFlash = Math.Max(0, CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.HitFlashTicks, 0) - 1);

            ship.SetProperty(CombatItemProperties.CooldownTicks, cooldown);
            ship.SetProperty(CombatItemProperties.FiringFlashTicks, firingFlash);
            ship.SetProperty(CombatItemProperties.HitFlashTicks, hitFlash);

            if (health > 0)
            {
                Vector position = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position);
                Vector speed = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Speed);
                int radius = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                Vector nextPosition = CombatVectorMath.ClampToArena(position + speed, arenaWidth, arenaHeight, radius);
                ship.SetProperty(GameItemProperty.Position, nextPosition);
            }

        });
    }
}
