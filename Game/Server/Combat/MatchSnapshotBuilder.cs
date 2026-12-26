using System.Collections.Immutable;
using Game;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Pregame;

namespace GameServer.Combat;

public static class MatchSnapshotBuilder
{
    public static MatchSnapshotDto Build(MatchRecord matchRecord, IReadOnlyGameScope? scope)
    {
        ArgumentNullException.ThrowIfNull(matchRecord);

        ImmutableArray<MatchSnapshotParticipantDto> participants = matchRecord.Participants
            .Select(participant => new MatchSnapshotParticipantDto(
                participant.PlayerId.Value,
                participant.ShipId,
                participant.IsBot, participant.TeamId))
            .ToImmutableArray();

        if (scope is null)
        {
            return new MatchSnapshotDto(
                matchRecord.MatchId.ToString(),
                matchRecord.RuleSetId.Value,
                matchRecord.Status.ToString(),
                matchRecord.CurrentTick,
                matchRecord.MaxTicks,
                1200,
                800,
                matchRecord.WinnerPlayerId,
                matchRecord.CompletionReason,
                participants,
                [])
            { WinnerPlayerIds = matchRecord.WinnerPlayerIds, RuleVersion = matchRecord.RuleSet.Version };
        }

        IReadOnlyGameItem? meta = scope.Contains(CombatItemProperties.MatchMetaItemId)
            ? scope.GetItem(CombatItemProperties.MatchMetaItemId)
            : null;
        string status = meta is null
            ? matchRecord.Status.ToString()
            : CombatVectorMath.ReadStringProperty(meta, CombatItemProperties.MatchStatus, matchRecord.Status.ToString());
        int tick = meta is null
            ? matchRecord.CurrentTick
            : CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MatchTick, matchRecord.CurrentTick);
        int maxTicks = meta is null
            ? matchRecord.MaxTicks
            : CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MaxTicks, matchRecord.MaxTicks);
        int arenaWidth = meta is null
            ? 1200
            : CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ArenaWidth, 1200);
        int arenaHeight = meta is null
            ? 800
            : CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ArenaHeight, 800);
        string rawWinner = meta is null
            ? matchRecord.WinnerPlayerId ?? string.Empty
            : CombatVectorMath.ReadStringProperty(meta, CombatItemProperties.WinnerPlayerId, matchRecord.WinnerPlayerId ?? string.Empty);
        string rawReason = meta is null
            ? matchRecord.CompletionReason ?? string.Empty
            : CombatVectorMath.ReadStringProperty(meta, CombatItemProperties.CompletionReason, matchRecord.CompletionReason ?? string.Empty);

        ImmutableArray<MatchSnapshotItemDto> items = scope.ItemIds
            .Where(itemId => !string.Equals(itemId, CombatItemProperties.MatchMetaItemId, StringComparison.Ordinal))
            .OrderBy(itemId => itemId, StringComparer.Ordinal)
            .Select(itemId => MapItem(itemId, scope.GetItem(itemId)))
            .ToImmutableArray();

        return new MatchSnapshotDto(
            matchRecord.MatchId.ToString(),
            matchRecord.RuleSetId.Value,
            status,
            tick,
            maxTicks,
            arenaWidth,
            arenaHeight,
            string.IsNullOrWhiteSpace(rawWinner) ? null : rawWinner,
            string.IsNullOrWhiteSpace(rawReason) ? null : rawReason,
            participants,
            items)
        { WinnerPlayerIds = matchRecord.WinnerPlayerIds, RuleVersion = matchRecord.RuleSet.Version };
    }

    private static MatchSnapshotItemDto MapItem(string itemId, IReadOnlyGameItem item)
    {
        Vector position = CombatVectorMath.ReadVectorProperty(item, GameItemProperty.Position);
        Vector speed = CombatVectorMath.ReadVectorProperty(item, GameItemProperty.Speed);
        return new MatchSnapshotItemDto(
            itemId,
            CombatVectorMath.ReadStringProperty(item, GameItemProperty.DomainType, "Unknown"),
            CombatVectorMath.ReadStringProperty(item, GameItemProperty.Owner, string.Empty),
            position.Coordinates.Count > 0 ? position.Coordinates[0] : 0,
            position.Coordinates.Count > 1 ? position.Coordinates[1] : 0,
            speed.Coordinates.Count > 0 ? speed.Coordinates[0] : 0,
            speed.Coordinates.Count > 1 ? speed.Coordinates[1] : 0,
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.AngleDegrees, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.Direction, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.Thrust, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.Health, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.MaxHealth, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.CooldownTicks, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.Radius, 12),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.Score, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.FiringFlashTicks, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.HitFlashTicks, 0),
            CombatVectorMath.ReadIntProperty(item, CombatItemProperties.RemainingLifetimeTicks, 0),
            CombatVectorMath.ReadBoolProperty(item, CombatItemProperties.IsBot));
    }
}
