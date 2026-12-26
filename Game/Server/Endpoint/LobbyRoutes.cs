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

internal sealed class LobbyRoutes(PrivateLobbyService _lobbyService, Func<JsonElement, GameRuleSetId> resolveRuleSet)
{
    private const string InviteCodeFieldName = "inviteCode";
    internal AuthHttpResponse HandleLobbyCreate(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _lobbyService
                    .CreateLobby(playerContext, resolveRuleSet(rootElement))
                    .Match(
                        lobby => CreateJsonResponse(HttpStatusCode.Created, MapLobby(lobby)),
                        CreateFailureResponse),
                CreateFailureResponse));

    internal AuthHttpResponse HandleLobbyJoin(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _lobbyService
                    .JoinLobby(playerContext, ReadStringProperty(rootElement, InviteCodeFieldName))
                    .Match(
                        joinResult => CreateJsonResponse(
                            HttpStatusCode.OK,
                            new
                            {
                                lobby = MapLobby(joinResult.Lobby),
                                matchId = joinResult.Match?.MatchId.ToString(),
                                ruleSetId = joinResult.Lobby.RuleSetId.Value,
                                participants = (joinResult.Match?.Participants ?? []).Select(participant => new
                                {
                                    playerId = participant.PlayerId.Value,
                                    shipId = participant.ShipId,
                                    teamId = participant.TeamId,
                                    isBot = participant.IsBot
                                })
                            }),
                        CreateFailureResponse),
                CreateFailureResponse));

    internal AuthHttpResponse HandleLobbyClose(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _lobbyService
                    .CloseLobby(playerContext, ReadStringProperty(rootElement, InviteCodeFieldName))
                    .Match(
                        lobby => CreateJsonResponse(HttpStatusCode.OK, MapLobby(lobby)),
                        CreateFailureResponse),
                CreateFailureResponse));

    private static object MapLobby(PrivateLobby lobby) =>
        new
        {
            inviteCode = lobby.InviteCode,
            hostPlayerId = lobby.HostPlayer.PlayerId.Value,
            guestPlayerId = lobby.GuestPlayerId?.Value,
            ruleSetId = lobby.RuleSetId.Value,
            status = lobby.Status.ToString(),
            createdAtUtc = lobby.CreatedAtUtc,
            expiresAtUtc = lobby.ExpiresAtUtc,
            matchId = lobby.MatchId?.ToString(),
            approvedRules = lobby.EffectiveApprovedRules.Select(rule => new
            {
                ruleId = rule.RuleId,
                name = rule.Name,
                value = rule.Value
            })
        };
}
