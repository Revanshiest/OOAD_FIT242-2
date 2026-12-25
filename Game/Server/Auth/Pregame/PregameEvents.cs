using System.Collections.Immutable;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Pregame;

public sealed record MatchSearchStartedEvent(
    PlayerId PlayerId,
    SessionId SessionId,
    GameRuleSetId RuleSetId,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record ClientQueuedForMatchEvent(
    PlayerId PlayerId,
    SessionId SessionId,
    GameRuleSetId RuleSetId,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record PlayersLaunchedIntoMatchEvent(
    MatchId MatchId,
    ImmutableArray<PlayerId> PlayerIds,
    GameRuleSetId RuleSetId,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record MatchCreationStartedEvent(
    MatchId MatchId,
    ImmutableArray<PlayerId> PlayerIds,
    GameRuleSetId RuleSetId,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record GameRulesRetrievedEvent(
    MatchId MatchId,
    GameRuleSet RuleSet,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record RuleProcessingStartedEvent(
    PlayerId PlayerId,
    GameRuleSetId RuleSetId,
    GameRuleDefinition Rule,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record SelectedRuleIncludedInGameRulesEvent(
    GameRuleSetId RuleSetId,
    GameRuleDefinition Rule,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record RuleSelectionModeEnteredEvent(
    PlayerId PlayerId,
    SessionId SessionId,
    GameRuleSetId RuleSetId,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;

public sealed record RuleSelectionWindowOpenedEvent(
    PlayerId PlayerId,
    SessionId SessionId,
    GameRuleSetId RuleSetId,
    DateTimeOffset OccurredAtUtc) : IAuthDomainEvent;
