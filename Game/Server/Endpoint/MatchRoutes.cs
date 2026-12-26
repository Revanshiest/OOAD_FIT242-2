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

internal sealed class MatchRoutes(MatchRegistry _matchRegistry, IMatchScopeReader _matchCreationPort, PrimaryRouter _primaryRouter)
{
    internal AuthHttpResponse HandleMatchSnapshot(
        AuthenticatedPlayerContext playerContext,
        AuthHttpRequest request,
        string normalizedPath) =>
        RequireMethod(request, "GET", () =>
        {
            string rawMatchId = ExtractMatchIdSegment(normalizedPath, PregameHttpRoutes.SnapshotSuffix);
            if (!Guid.TryParse(rawMatchId, out Guid matchGuid))
            {
                return CreateFailureResponse(
                    new PregameFailure(PregameErrorCode.MatchNotFound, "Match identifier is invalid."));
            }

            MatchId matchId = new(matchGuid);
            return _matchRegistry.TryGetMatch(matchId).Match(
                matchRecord =>
                {
                    if (!matchRecord.IncludesPlayer(playerContext.PlayerId))
                    {
                        return CreateFailureResponse(
                            new PregameFailure(
                                PregameErrorCode.NotMatchParticipant,
                                "Only match participants may read the match snapshot."));
                    }

                    IReadOnlyGameScope? scope = _matchCreationPort.TryGetMatchScope(matchId);
                    MatchSnapshotDto snapshot = MatchSnapshotBuilder.Build(matchRecord, scope);
                    return CreateJsonResponse(HttpStatusCode.OK, snapshot);
                },
                () => CreateFailureResponse(
                    new PregameFailure(PregameErrorCode.MatchNotFound, "Match was not found.")));
        });

    internal AuthHttpResponse HandleMatchForfeit(
        AuthenticatedPlayerContext playerContext,
        AuthHttpRequest request,
        string normalizedPath) =>
        RequireMethod(request, "POST", () =>
        {
            string rawMatchId = ExtractMatchIdSegment(normalizedPath, PregameHttpRoutes.ForfeitSuffix);
            if (!Guid.TryParse(rawMatchId, out Guid matchGuid))
            {
                return CreateFailureResponse(
                    new PregameFailure(PregameErrorCode.MatchNotFound, "Match identifier is invalid."));
            }

            MatchId matchId = new(matchGuid);
            return _matchRegistry.TryGetMatch(matchId).Match(
                matchRecord =>
                {
                    if (!matchRecord.IncludesPlayer(playerContext.PlayerId))
                    {
                        return CreateFailureResponse(
                            new PregameFailure(
                                PregameErrorCode.NotMatchParticipant,
                                "Only match participants may forfeit the match."));
                    }

                    InboundMessage forfeitMessage = new(
                        WorkerMatchLauncher.ComputeRoutingKey(matchId),
                        matchId.ToString(),
                        string.Empty,
                        CombatCommandNames.ServerForfeitMatch,
                        JsonSerializer.Serialize(new { playerId = playerContext.PlayerId.Value }));
                    return _primaryRouter.TryDispatch(forfeitMessage).IsEnqueued
                        ? CreateJsonResponse(HttpStatusCode.OK, new { accepted = true, matchId = matchId.ToString() })
                        : CreateFailureResponse(new(PregameErrorCode.NoWorkersAvailable, "Forfeit was not queued."));
                },
                () => CreateFailureResponse(
                    new PregameFailure(PregameErrorCode.MatchNotFound, "Match was not found.")));
        });

    private static string ExtractMatchIdSegment(string normalizedPath, string suffix)
    {
        int startIndex = PregameHttpRoutes.MatchesPrefix.Length;
        int length = normalizedPath.Length - startIndex - suffix.Length;
        return length > 0 ? normalizedPath.Substring(startIndex, length) : string.Empty;
    }
}
