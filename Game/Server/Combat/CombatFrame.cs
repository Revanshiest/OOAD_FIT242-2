using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

public sealed class CombatFrame(IScope scope, IMutableGameItem meta, int tick, int pickupInterval, int healAmount)
{
    public IScope Scope { get; } = scope;
    public int Tick { get; } = tick;
    public int Width { get; } = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ArenaWidth, 1200);
    public int Height { get; } = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ArenaHeight, 800);
    public int MaxTicks { get; } = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MaxTicks, 1800);
    public int PickupInterval { get; } = Math.Max(30, pickupInterval);
    public int HealAmount { get; } = Math.Max(5, healAmount);
    public ImmutableArray<string> ShipIds { get; } = ReadIds(scope, CombatItemProperties.ShipType);
    public ImmutableArray<string> MeteoriteIds { get; } = ReadIds(scope, CombatItemProperties.MeteoriteType);
    public ImmutableArray<string> TorpedoIds { get; } = ReadIds(scope, CombatItemProperties.TorpedoType);
    public ImmutableArray<string> PickupIds { get; } = ReadIds(scope, CombatItemProperties.PickupType);
    public ImmutableArray<string> Ids(string type) => ReadIds(Scope, type);

    public string? ReadRule(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var key = CombatItemProperties.RuleKey(id);
        return meta.PropertyNames.Contains(key, StringComparer.Ordinal) ? meta.GetProperty(key) as string : null;
    }

    private static ImmutableArray<string> ReadIds(IScope scope, string type) =>
        scope.ItemIds.Where(id => CombatVectorMath.ReadStringProperty(
            scope.GetItem(id), GameItemProperty.DomainType, string.Empty) == type).ToImmutableArray();
}
