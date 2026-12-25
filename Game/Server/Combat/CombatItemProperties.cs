using System.Collections.Frozen;

namespace GameServer.Combat;

public static class CombatItemProperties
{
    public const string MatchMetaItemId = "__match_meta__";

    public const string ShipType = "Ship";
    public const string TorpedoType = "Torpedo";
    public const string MeteoriteType = "Meteorite";
    public const string PickupType = "Pickup";
    public const string MatchMetaType = "MatchMeta";

    public const string AngleDegrees = "AngleDegrees";
    public const string Direction = "Direction";
    public const string Thrust = "Thrust";
    public const string Health = "Health";
    public const string MaxHealth = "MaxHealth";
    public const string CooldownTicks = "CooldownTicks";
    public const string RemainingLifetimeTicks = "RemainingLifetimeTicks";
    public const string Radius = "Radius";
    public const string Damage = "Damage";
    public const string IsBot = "IsBot";
    public const string Score = "Score";
    public const string FiringFlashTicks = "FiringFlashTicks";
    public const string HitFlashTicks = "HitFlashTicks";

    public const string MatchStatus = "Status";
    public const string MatchTick = "Tick";
    public const string MaxTicks = "MaxTicks";
    public const string ArenaWidth = "ArenaWidth";
    public const string ArenaHeight = "ArenaHeight";
    public const string WinnerPlayerId = "WinnerPlayerId";
    public const string CompletionReason = "CompletionReason";
    public const string ParticipantIds = "ParticipantIds";
    public const string NextProjectileSequence = "NextProjectileSequence";
    public const string ProjectileDamageConfig = "ProjectileDamageConfig";
    public const string ProjectileSpeedConfig = "ProjectileSpeedConfig";
    public const string ProjectileLifetimeConfig = "ProjectileLifetimeConfig";
    public const string FireCooldownConfig = "FireCooldownConfig";
    public const string ShipMaxSpeedConfig = "ShipMaxSpeedConfig";
}

public static class CombatCommandNames
{
    public const string Rotate = "Rotate";
    public const string Accelerate = "Accelerate";
    public const string Brake = "Brake";
    public const string Stop = "Stop";
    public const string Fire = "Fire";

    public const string ServerInitializeMatch = "Server.Match.Initialize";
    public const string ServerAdvanceTick = "Server.Match.Tick";
    public const string ServerForfeitMatch = "Server.Match.Forfeit";

    public static readonly FrozenSet<string> OwnedShipCommands =
        new[] { Rotate, Accelerate, Brake, Stop, Fire }
            .ToFrozenSet(StringComparer.Ordinal);
}
