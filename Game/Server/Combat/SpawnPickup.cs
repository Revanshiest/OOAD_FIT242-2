using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

internal sealed class SpawnPickup(CombatFrame frame) : ICommand
{
    public void Execute()
    {
        var nextTick = frame.Tick;
        var arenaWidth = frame.Width;
        var arenaHeight = frame.Height;
        if (nextTick % frame.PickupInterval != 0 || frame.Ids(CombatItemProperties.PickupType).Length > 0)
        {
            return;
        }

        int offsetX = (nextTick * 17) % Math.Max(200, arenaWidth - 240) + 120;
        int offsetY = (nextTick * 31) % Math.Max(160, arenaHeight - 200) + 100;
        string pickupId = $"pickup-{nextTick}";
        GameItemCreationSpecification specification = new(
            pickupId,
            CombatItemProperties.PickupType,
            new Vector([offsetX, offsetY]),
            new Vector([0, 0]));
        new CreateGameItemPipeline(frame.Scope, specification).Build().Execute();
        frame.Scope.GetItem(pickupId).RequireMutable().SetProperty(CombatItemProperties.Radius, 16);
    }
}
