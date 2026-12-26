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

internal sealed class RuleRoutes(DefaultRuleCatalog _ruleCatalog, PrivateLobbyService _lobbyService)
{
    private const string RuleSetIdFieldName = "ruleSetId";
    private const string InviteCodeFieldName = "inviteCode";
    private const string RuleIdFieldName = "ruleId";
    private const string RuleNameFieldName = "name";
    private const string RuleValueFieldName = "value";
    private const string RuleObjectFieldName = "rule";
    internal AuthHttpResponse HandleRulesPresets(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "GET", () =>
            CreateJsonResponse(
                HttpStatusCode.OK,
                new
                {
                    version = _ruleCatalog.Book.Version,
                    presets = _ruleCatalog.GetPresets().Select(preset => new
                    {
                        ruleSetId = preset.RuleSetId.Value,
                        rules = preset.Rules.Select(rule => new
                        {
                            ruleId = rule.RuleId,
                            name = rule.Name,
                            value = rule.Value
                        })
                    }),
                    availableRules = _ruleCatalog.GetAvailableOptionalRules().Select(rule => new
                    {
                        ruleId = rule.RuleId,
                        name = rule.Name,
                        value = rule.Value
                    })
                }));

    internal AuthHttpResponse HandleRulesReplace(AuthenticatedPlayerContext player, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () => ParseJsonObject(request.RequestBody).Match(root =>
        {
            if (!root.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Object)
            {
                return CreateFailureResponse(new(PregameErrorCode.InvalidRule, "Expected a rules object."));
            }

            var code = ReadStringProperty(root, InviteCodeFieldName);
            var selection = RuleJson.ReadChanges(rules);
            var result = string.IsNullOrWhiteSpace(code)
                ? _ruleCatalog.ReplaceSelection(player, ResolveRuleSetId(root), selection)
                : _lobbyService.ReplaceSelection(player, code, selection);
            return result.Match(model => CreateJsonResponse(HttpStatusCode.OK, MapReadModel(model)), CreateFailureResponse);
        }, CreateFailureResponse));

    internal AuthHttpResponse HandleRulesSelect(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _ruleCatalog
                    .SelectRuleSet(new StartSelectingGameRulesCommand(playerContext, ResolveRuleSetId(rootElement)))
                    .Match(
                        readModel => CreateJsonResponse(HttpStatusCode.OK, MapReadModel(readModel)),
                        CreateFailureResponse),
                CreateFailureResponse));

    internal AuthHttpResponse HandleRulesApprove(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement =>
                {
                    string inviteCode = ReadStringProperty(rootElement, InviteCodeFieldName);
                    GameRuleSetId ruleSetId = ResolveRuleSetId(rootElement);
                    Option<GameRuleDefinition> ruleOption = ExtractRuleDefinition(rootElement);
                    return ruleOption.Match(
                        rule =>
                        {
                            PregameResult<RuleSelectionReadModel> result = string.IsNullOrWhiteSpace(inviteCode)
                                ? _ruleCatalog.ApproveRuleForPlayer(new ApproveRuleInRuleListCommand(playerContext, ruleSetId, rule))
                                : _lobbyService.ApproveLobbyRule(playerContext, inviteCode, rule);
                            return result.Match(
                                readModel => CreateJsonResponse(HttpStatusCode.OK, MapReadModel(readModel)),
                                CreateFailureResponse);
                        },
                        () => CreateFailureResponse(
                            new PregameFailure(PregameErrorCode.InvalidRule, "A valid rule definition or ruleId is required.")));
                },
                CreateFailureResponse));

    internal AuthHttpResponse HandleRulesUnapprove(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement =>
                {
                    string inviteCode = ReadStringProperty(rootElement, InviteCodeFieldName);
                    string ruleId = ReadStringProperty(rootElement, RuleIdFieldName);
                    GameRuleSetId ruleSetId = ResolveRuleSetId(rootElement);
                    PregameResult<RuleSelectionReadModel> result = string.IsNullOrWhiteSpace(inviteCode)
                        ? _ruleCatalog.RemoveApprovedRuleForPlayer(playerContext, ruleSetId, ruleId)
                        : _lobbyService.RemoveLobbyRule(playerContext, inviteCode, ruleId);
                    return result.Match(
                        readModel => CreateJsonResponse(HttpStatusCode.OK, MapReadModel(readModel)),
                        CreateFailureResponse);
                },
                CreateFailureResponse));

    internal AuthHttpResponse HandleRulesReadModel(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "GET", () =>
        {
            string? inviteCode = ReadQueryParameter(request.QueryString, InviteCodeFieldName);
            if (!string.IsNullOrWhiteSpace(inviteCode))
            {
                return _lobbyService.GetLobbyRulesReadModel(playerContext, inviteCode).Match(
                    readModel => CreateJsonResponse(HttpStatusCode.OK, MapReadModel(readModel)),
                    CreateFailureResponse);
            }

            string rawRuleSetId = ReadQueryParameter(request.QueryString, RuleSetIdFieldName) ?? _ruleCatalog.GetPresets()[0].RuleSetId.Value;
            GameRuleSetId ruleSetId = GameRuleSetId.TryCreate(rawRuleSetId)
                .Match(parsed => parsed, _ => new GameRuleSetId(_ruleCatalog.GetPresets()[0].RuleSetId.Value));

            return _ruleCatalog.GetReadModel(playerContext, ruleSetId).Match(
                readModel => CreateJsonResponse(HttpStatusCode.OK, MapReadModel(readModel)),
                () => CreateFailureResponse(
                    new PregameFailure(PregameErrorCode.RuleSetNotFound, $"Rule set '{ruleSetId}' was not found.")));
        });

    private Option<GameRuleDefinition> ExtractRuleDefinition(JsonElement rootElement)
    {
        if (rootElement.TryGetProperty(RuleObjectFieldName, out JsonElement ruleElement)
            && ruleElement.ValueKind == JsonValueKind.Object)
        {
            string ruleId = ReadStringProperty(ruleElement, RuleIdFieldName);
            string ruleName = ReadStringProperty(ruleElement, RuleNameFieldName);
            string ruleValue = ReadStringProperty(ruleElement, RuleValueFieldName);
            return !string.IsNullOrWhiteSpace(ruleId) && !string.IsNullOrWhiteSpace(ruleName)
                ? Option<GameRuleDefinition>.Some(new GameRuleDefinition(ruleId, ruleName, ruleValue))
                : Option<GameRuleDefinition>.None;
        }

        string requestedRuleId = ReadStringProperty(rootElement, RuleIdFieldName);
        if (string.IsNullOrWhiteSpace(requestedRuleId))
        {
            return Option<GameRuleDefinition>.None;
        }

        string customValue = ReadStringProperty(rootElement, RuleValueFieldName);
        return _ruleCatalog.FindOptionalRuleById(requestedRuleId).Match(
            existingRule => Option<GameRuleDefinition>.Some(
                string.IsNullOrWhiteSpace(customValue)
                    ? existingRule
                    : existingRule with { Value = customValue }),
            () => Option<GameRuleDefinition>.None);
    }

    private object MapReadModel(RuleSelectionReadModel readModel) =>
        new
        {
            playerId = readModel.PlayerId.Value,
            sessionId = readModel.SessionId.Value,
            ruleSetId = readModel.RuleSetId.Value,
            version = _ruleCatalog.Book.Version,
            availableRules = readModel.AvailableRules.Select(rule => new
            {
                range = _ruleCatalog.Book.Range(rule.RuleId),
                ruleId = rule.RuleId,
                name = rule.Name,
                value = rule.Value
            }),
            approvedRules = readModel.ApprovedRules.Select(rule => new
            {
                ruleId = rule.RuleId,
                name = rule.Name,
                value = rule.Value
            }),
            updatedAtUtc = readModel.UpdatedAtUtc
        };

    internal GameRuleSetId ResolveRuleSetId(JsonElement rootElement)
    {
        string rawRuleSetId = ReadStringProperty(rootElement, RuleSetIdFieldName);
        return string.IsNullOrWhiteSpace(rawRuleSetId)
            ? new GameRuleSetId(_ruleCatalog.GetPresets()[0].RuleSetId.Value)
            : new GameRuleSetId(rawRuleSetId.Trim());
    }
}
