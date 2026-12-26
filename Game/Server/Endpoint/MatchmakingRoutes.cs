using System.Collections.Frozen;
using System.Net;
using System.Text.Json;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Messaging;
using GameServer.Pregame;
using GameServer.Routing;
using GameServer.Scaling;
using static GameServer.Endpoint.PregameResponses;

namespace GameServer.Endpoint;

internal sealed class MatchmakingRoutes(MatchmakingPool _matchmakingPool, Func<JsonElement, GameRuleSetId> resolveRuleSet)
{
    private const string TrainingWithBotFieldName = "trainingWithBot";
    private const string ModeFieldName = "mode";
    internal AuthHttpResponse HandleMatchmakingJoin(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement =>
                {
                    GameRuleSetId ruleSetId = resolveRuleSet(rootElement);
                    bool wantsBot = ReadBooleanProperty(rootElement, TrainingWithBotFieldName)
                        || string.Equals(ReadStringProperty(rootElement, ModeFieldName), "bot", StringComparison.OrdinalIgnoreCase);

                    PregameResult<MatchmakingSearchStatus> result = wantsBot
                        ? _matchmakingPool.StartBotTrainingMatch(playerContext, ruleSetId)
                        : _matchmakingPool.StartSearch(new OrderStartGameCommand(playerContext, ruleSetId));

                    return result.Match(
                        status => CreateJsonResponse(HttpStatusCode.OK, MapSearchStatus(status)),
                        CreateFailureResponse);
                },
                failure => CreateFailureResponse(failure)));

    internal AuthHttpResponse HandleMatchmakingTraining(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _matchmakingPool
                    .StartBotTrainingMatch(playerContext, resolveRuleSet(rootElement))
                    .Match(
                        status => CreateJsonResponse(HttpStatusCode.OK, MapSearchStatus(status)),
                        CreateFailureResponse),
                CreateFailureResponse));

    internal AuthHttpResponse HandleMatchmakingCancel(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            _matchmakingPool.CancelSearch(playerContext).Match(
                cancelled => CreateJsonResponse(HttpStatusCode.OK, new { cancelled }),
                CreateFailureResponse));

    internal AuthHttpResponse HandleMatchmakingStatus(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "GET", () =>
            CreateJsonResponse(HttpStatusCode.OK, MapSearchStatus(_matchmakingPool.GetStatus(playerContext))));

    private static object MapSearchStatus(MatchmakingSearchStatus status) =>
        new
        {
            state = status.State,
            ruleSetId = status.RuleSetId?.Value,
            enqueuedAtUtc = status.EnqueuedAtUtc,
            matchId = status.MatchId?.ToString(),
            isBotMatch = status.IsBotMatch,
            queuePosition = status.QueuePosition,
            elapsedSeconds = status.ElapsedSeconds,
            fallbackToBotEligible = status.FallbackToBotEligible
        };
}
