using System.Collections.Immutable;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Pregame;

public interface IPregameEntryGateway
{
    AuthResult<AuthenticatedPlayerContext> Authorize(string rawAccessToken);
}

public interface IMatchLaunchRulePolicy
{
    Option<EnterMatchCommand> Evaluate(
        GameRuleSetId ruleSetId,
        IReadOnlyCollection<AuthenticatedPlayerContext> queuedPlayers);
}

public interface IMatchmakingPoolPort
{
    ClientQueuedForMatchEvent Enqueue(EnqueuePlayerInMatchmakingPoolCommand command);
}

public interface IMatchCreationPort
{
    MatchCreationStartedEvent StartMatch(StartMatchWithPlayersCommand command);
    GameRulesRetrievedEvent GetRules(GetGameRulesCommand command);
}

public interface IRuleApprovalPort
{
    RuleProcessingStartedEvent BeginApproval(ApproveRuleInRuleListCommand command);
    SelectedRuleIncludedInGameRulesEvent IncludeRule(AddRuleToGameRuleListCommand command);
}

public interface IPregameRuleSelectionReadModelQuery
{
    Option<RuleSelectionReadModel> GetReadModel(AuthenticatedPlayerContext player, GameRuleSetId ruleSetId);
}
