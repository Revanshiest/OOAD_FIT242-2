using System.Collections.Immutable;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Pregame;

public sealed record RuleSelectionReadModel(
    PlayerId PlayerId,
    SessionId SessionId,
    GameRuleSetId RuleSetId,
    ImmutableArray<GameRuleDefinition> AvailableRules,
    ImmutableArray<GameRuleDefinition> ApprovedRules,
    DateTimeOffset UpdatedAtUtc);
