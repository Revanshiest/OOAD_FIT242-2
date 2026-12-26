using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;

namespace GameServer.Combat;

public sealed record ShipSpawnSpec(
    string ShipId,
    string OwnerPlayerId,
    int PositionX,
    int PositionY,
    int AngleDegrees,
    int MaxHealth,
    int Radius,
    bool IsBot, string TeamId = "");

public sealed record MeteoriteSpawnSpec(
    string ItemId,
    int PositionX,
    int PositionY,
    int Radius);

public sealed record MatchCombatParameters(
    int ArenaWidth,
    int ArenaHeight,
    int MaxTicks,
    int ShipMaxSpeed,
    int ShipAccelerationStep,
    int ShipTurnRateDegrees,
    int ProjectileSpeed,
    int ProjectileDamage,
    int ProjectileLifetimeTicks,
    int FireCooldownTicks,
    int ShipCollisionRadius,
    int ProjectileCollisionRadius,
    int PickupSpawnIntervalTicks,
    int PickupHealAmount);

public sealed record MatchInitializationPayload(
    MatchId MatchId,
    MatchCombatParameters Parameters,
    ImmutableArray<ShipSpawnSpec> Ships,
    ImmutableArray<MeteoriteSpawnSpec> Meteorites)
{
    public ImmutableArray<GameRuleDefinition> Rules { get; init; } = [];
}

public sealed record MatchCompletionEvent(
    MatchId MatchId,
    string? WinnerPlayerId,
    string CompletionReason,
    int FinalTick)
{
    public ImmutableArray<string> WinnerPlayerIds { get; init; } = WinnerPlayerId is null ? [] : [WinnerPlayerId];
}

public sealed record MatchSnapshotParticipantDto(
    string PlayerId,
    string ShipId,
    bool IsBot, string TeamId = "");

public sealed record MatchSnapshotItemDto(
    string ItemId,
    string Type,
    string Owner,
    int PositionX,
    int PositionY,
    int VelocityX,
    int VelocityY,
    int AngleDegrees,
    int Direction,
    int Thrust,
    int Health,
    int MaxHealth,
    int CooldownTicks,
    int Radius,
    int Score,
    int FiringFlashTicks,
    int HitFlashTicks,
    int RemainingLifetimeTicks,
    bool IsBot);

public sealed record MatchSnapshotDto(
    string MatchId,
    string RuleSetId,
    string Status,
    int Tick,
    int MaxTicks,
    int ArenaWidth,
    int ArenaHeight,
    string? WinnerPlayerId,
    string? CompletionReason,
    ImmutableArray<MatchSnapshotParticipantDto> Participants,
    ImmutableArray<MatchSnapshotItemDto> Items)
{
    public ImmutableArray<string> WinnerPlayerIds { get; init; } = WinnerPlayerId is null ? [] : [WinnerPlayerId];
    public string? RuleVersion { get; init; }
}
