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

public sealed class PregameHttpRouteHandler : IHttpRequestHandler
{
    private const string BearerPrefix = "Bearer ";
    private readonly IPregameEntryGateway _entryGateway;
    private readonly MatchRoutes _matches;
    private readonly FrozenDictionary<string, Func<AuthenticatedPlayerContext, AuthHttpRequest, AuthHttpResponse>> _exactRouteHandlers;

    public PregameHttpRouteHandler(
        IPregameEntryGateway entryGateway,
        MatchmakingPool matchmakingPool,
        PrivateLobbyService lobbyService,
        DefaultRuleCatalog ruleCatalog,
        MatchRegistry matchRegistry,
        IMatchScopeReader matchCreationPort,
        WorkerPool workerPool,
        PrimaryRouter primaryRouter,
        TimeProvider timeProvider)
    {
        _entryGateway = entryGateway ?? throw new ArgumentNullException(nameof(entryGateway));
        RuleRoutes rules = new(ruleCatalog, lobbyService);
        MatchmakingRoutes search = new(matchmakingPool, rules.ResolveRuleSetId);
        LobbyRoutes rooms = new(lobbyService, rules.ResolveRuleSetId);
        ServerStatisticsRoute stats = new(workerPool, matchRegistry, matchmakingPool, timeProvider);
        _matches = new(matchRegistry, matchCreationPort, primaryRouter);

        _exactRouteHandlers = new Dictionary<string, Func<AuthenticatedPlayerContext, AuthHttpRequest, AuthHttpResponse>>(StringComparer.OrdinalIgnoreCase)
        {
            [PregameHttpRoutes.MatchmakingJoinPath] = search.HandleMatchmakingJoin,
            [PregameHttpRoutes.MatchmakingTrainingPath] = search.HandleMatchmakingTraining,
            [PregameHttpRoutes.MatchmakingCancelPath] = search.HandleMatchmakingCancel,
            [PregameHttpRoutes.MatchmakingStatusPath] = search.HandleMatchmakingStatus,
            [PregameHttpRoutes.LobbyCreatePath] = rooms.HandleLobbyCreate,
            [PregameHttpRoutes.LobbyJoinPath] = rooms.HandleLobbyJoin,
            [PregameHttpRoutes.LobbyClosePath] = rooms.HandleLobbyClose,
            [PregameHttpRoutes.RulesPresetsPath] = rules.HandleRulesPresets,
            [PregameHttpRoutes.RulesReplacePath] = rules.HandleRulesReplace,
            [PregameHttpRoutes.RulesSelectPath] = rules.HandleRulesSelect,
            [PregameHttpRoutes.RulesApprovePath] = rules.HandleRulesApprove,
            [PregameHttpRoutes.RulesUnapprovePath] = rules.HandleRulesUnapprove,
            [PregameHttpRoutes.RulesReadModelPath] = rules.HandleRulesReadModel,
            [PregameHttpRoutes.ServerStatsPath] = stats.HandleServerStats
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public bool CanHandle(string path)
    {
        string normalizedPath = NormalizePath(path);
        return _exactRouteHandlers.ContainsKey(normalizedPath)
            || IsMatchSnapshotPath(normalizedPath)
            || IsMatchForfeitPath(normalizedPath);
    }

    public Task<AuthHttpResponse> HandleAsync(AuthHttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string normalizedPath = NormalizePath(request.Path);
        string accessToken = ExtractBearerToken(request.AuthorizationHeader);
        AuthResult<AuthenticatedPlayerContext> authResult = _entryGateway.Authorize(accessToken);

        AuthHttpResponse response = authResult.Match(
            playerContext => DispatchAuthenticated(playerContext, request, normalizedPath),
            failure => CreateJsonResponse(
                HttpStatusCode.Unauthorized,
                new { errorCode = failure.ErrorCode.ToString(), message = failure.Message }));

        return Task.FromResult(response);
    }

    private AuthHttpResponse DispatchAuthenticated(
        AuthenticatedPlayerContext playerContext,
        AuthHttpRequest request,
        string normalizedPath)
    {
        if (_exactRouteHandlers.TryGetValue(normalizedPath, out var handler))
        {
            return handler(playerContext, request);
        }

        if (IsMatchSnapshotPath(normalizedPath))
        {
            return _matches.HandleMatchSnapshot(playerContext, request, normalizedPath);
        }

        if (IsMatchForfeitPath(normalizedPath))
        {
            return _matches.HandleMatchForfeit(playerContext, request, normalizedPath);
        }

        return CreateJsonResponse(
            HttpStatusCode.NotFound,
            new { errorCode = "RouteNotFound", message = "Requested route was not found." });
    }

    private static string ExtractBearerToken(string? authorizationHeader)
    {
        string normalizedHeader = (authorizationHeader ?? string.Empty).Trim();
        return normalizedHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? normalizedHeader[BearerPrefix.Length..].Trim()
            : string.Empty;
    }

    private static string NormalizePath(string? path)
    {
        string trimmed = (path ?? string.Empty).Trim();
        return trimmed.Length > 1 ? trimmed.TrimEnd('/') : trimmed;
    }

    private static bool IsMatchSnapshotPath(string normalizedPath) =>
        normalizedPath.StartsWith(PregameHttpRoutes.MatchesPrefix, StringComparison.OrdinalIgnoreCase)
        && normalizedPath.EndsWith(PregameHttpRoutes.SnapshotSuffix, StringComparison.OrdinalIgnoreCase);

    private static bool IsMatchForfeitPath(string normalizedPath) =>
        normalizedPath.StartsWith(PregameHttpRoutes.MatchesPrefix, StringComparison.OrdinalIgnoreCase)
        && normalizedPath.EndsWith(PregameHttpRoutes.ForfeitSuffix, StringComparison.OrdinalIgnoreCase);
}
