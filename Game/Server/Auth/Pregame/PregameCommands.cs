using System.Collections.Immutable;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Pregame;

public sealed record OrderStartGameCommand(
    AuthenticatedPlayerContext Player,
    GameRuleSetId RuleSetId);

public sealed record EnqueuePlayerInMatchmakingPoolCommand(
    AuthenticatedPlayerContext Player,
    GameRuleSetId RuleSetId);

public sealed record EnterMatchCommand(
    MatchId MatchId,
    ImmutableArray<AuthenticatedPlayerContext> Players,
    GameRuleSetId RuleSetId);

public sealed record StartMatchWithPlayersCommand(
    MatchId MatchId,
    ImmutableArray<PlayerId> PlayerIds,
    GameRuleSetId RuleSetId);

public sealed record GetGameRulesCommand(
    MatchId MatchId,
    GameRuleSetId RuleSetId);

public sealed record ApproveRuleInRuleListCommand(
    AuthenticatedPlayerContext Player,
    GameRuleSetId RuleSetId,
    GameRuleDefinition Rule);

public sealed record AddRuleToGameRuleListCommand(
    GameRuleSetId RuleSetId,
    GameRuleDefinition Rule);

public sealed record StartSelectingGameRulesCommand(
    AuthenticatedPlayerContext Player,
    GameRuleSetId RuleSetId);

public sealed record OpenRuleSelectionWindowCommand(
    AuthenticatedPlayerContext Player,
    GameRuleSetId RuleSetId);
