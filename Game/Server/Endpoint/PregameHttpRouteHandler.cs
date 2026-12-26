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

namespace GameServer.Endpoint;

public sealed class PregameHttpRouteHandler : IAuthHttpRequestHandler
{
    private const string BearerPrefix = "Bearer ";
    private const string RuleSetIdFieldName = "ruleSetId";
    private const string InviteCodeFieldName = "inviteCode";
    private const string RuleIdFieldName = "ruleId";
    private const string RuleNameFieldName = "name";
    private const string RuleValueFieldName = "value";
    private const string RuleObjectFieldName = "rule";
    private const string TrainingWithBotFieldName = "trainingWithBot";
    private const string ModeFieldName = "mode";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private static readonly FrozenDictionary<PregameErrorCode, HttpStatusCode> StatusCodesByError =
        new Dictionary<PregameErrorCode, HttpStatusCode>
        {
            [PregameErrorCode.Unauthorized] = HttpStatusCode.Unauthorized,
            [PregameErrorCode.InvalidRuleSet] = HttpStatusCode.UnprocessableEntity,
            [PregameErrorCode.InvalidRule] = HttpStatusCode.UnprocessableEntity,
            [PregameErrorCode.RuleSetNotFound] = HttpStatusCode.NotFound,
            [PregameErrorCode.InvalidInviteCode] = HttpStatusCode.UnprocessableEntity,
            [PregameErrorCode.PlayerAlreadyQueued] = HttpStatusCode.Conflict,
            [PregameErrorCode.PlayerNotQueued] = HttpStatusCode.NotFound,
            [PregameErrorCode.PlayerAlreadyInMatch] = HttpStatusCode.Conflict,
            [PregameErrorCode.LobbyNotFound] = HttpStatusCode.NotFound,
            [PregameErrorCode.LobbyExpired] = HttpStatusCode.Gone,
            [PregameErrorCode.LobbyClosed] = HttpStatusCode.Conflict,
            [PregameErrorCode.LobbyAlreadyMatched] = HttpStatusCode.Conflict,
            [PregameErrorCode.CannotJoinOwnLobby] = HttpStatusCode.Conflict,
            [PregameErrorCode.NotLobbyOwner] = HttpStatusCode.Forbidden,
            [PregameErrorCode.MatchNotFound] = HttpStatusCode.NotFound,
            [PregameErrorCode.NotMatchParticipant] = HttpStatusCode.Forbidden,
            [PregameErrorCode.NoWorkersAvailable] = HttpStatusCode.ServiceUnavailable
        }.ToFrozenDictionary();

    private readonly IPregameEntryGateway _entryGateway;
    private readonly MatchmakingPool _matchmakingPool;
    private readonly PrivateLobbyService _lobbyService;
    private readonly DefaultRuleCatalog _ruleCatalog;
    private readonly MatchRegistry _matchRegistry;
    private readonly IMatchScopeReader _matchCreationPort;
    private readonly WorkerPool _workerPool;
    private readonly PrimaryRouter _primaryRouter;
    private readonly TimeProvider _timeProvider;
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
        _matchmakingPool = matchmakingPool ?? throw new ArgumentNullException(nameof(matchmakingPool));
        _lobbyService = lobbyService ?? throw new ArgumentNullException(nameof(lobbyService));
        _ruleCatalog = ruleCatalog ?? throw new ArgumentNullException(nameof(ruleCatalog));
        _matchRegistry = matchRegistry ?? throw new ArgumentNullException(nameof(matchRegistry));
        _matchCreationPort = matchCreationPort ?? throw new ArgumentNullException(nameof(matchCreationPort));
        _workerPool = workerPool ?? throw new ArgumentNullException(nameof(workerPool));
        _primaryRouter = primaryRouter ?? throw new ArgumentNullException(nameof(primaryRouter));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

        _exactRouteHandlers = new Dictionary<string, Func<AuthenticatedPlayerContext, AuthHttpRequest, AuthHttpResponse>>(StringComparer.OrdinalIgnoreCase)
        {
            [PregameHttpRoutes.MatchmakingJoinPath] = HandleMatchmakingJoin,
            [PregameHttpRoutes.MatchmakingTrainingPath] = HandleMatchmakingTraining,
            [PregameHttpRoutes.MatchmakingCancelPath] = HandleMatchmakingCancel,
            [PregameHttpRoutes.MatchmakingStatusPath] = HandleMatchmakingStatus,
            [PregameHttpRoutes.LobbyCreatePath] = HandleLobbyCreate,
            [PregameHttpRoutes.LobbyJoinPath] = HandleLobbyJoin,
            [PregameHttpRoutes.LobbyClosePath] = HandleLobbyClose,
            [PregameHttpRoutes.RulesPresetsPath] = HandleRulesPresets,
            [PregameHttpRoutes.RulesReplacePath] = HandleRulesReplace,
            [PregameHttpRoutes.RulesSelectPath] = HandleRulesSelect,
            [PregameHttpRoutes.RulesApprovePath] = HandleRulesApprove,
            [PregameHttpRoutes.RulesUnapprovePath] = HandleRulesUnapprove,
            [PregameHttpRoutes.RulesReadModelPath] = HandleRulesReadModel,
            [PregameHttpRoutes.ServerStatsPath] = HandleServerStats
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
            return HandleMatchSnapshot(playerContext, request, normalizedPath);
        }

        if (IsMatchForfeitPath(normalizedPath))
        {
            return HandleMatchForfeit(playerContext, request, normalizedPath);
        }

        return CreateJsonResponse(
            HttpStatusCode.NotFound,
            new { errorCode = "RouteNotFound", message = "Requested route was not found." });
    }

    private AuthHttpResponse HandleMatchmakingJoin(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement =>
                {
                    GameRuleSetId ruleSetId = ResolveRuleSetId(rootElement);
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

    private AuthHttpResponse HandleMatchmakingTraining(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _matchmakingPool
                    .StartBotTrainingMatch(playerContext, ResolveRuleSetId(rootElement))
                    .Match(
                        status => CreateJsonResponse(HttpStatusCode.OK, MapSearchStatus(status)),
                        CreateFailureResponse),
                CreateFailureResponse));

    private AuthHttpResponse HandleMatchmakingCancel(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            _matchmakingPool.CancelSearch(playerContext).Match(
                cancelled => CreateJsonResponse(HttpStatusCode.OK, new { cancelled }),
                CreateFailureResponse));

    private AuthHttpResponse HandleMatchmakingStatus(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "GET", () =>
            CreateJsonResponse(HttpStatusCode.OK, MapSearchStatus(_matchmakingPool.GetStatus(playerContext))));

    private AuthHttpResponse HandleLobbyCreate(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _lobbyService
                    .CreateLobby(playerContext, ResolveRuleSetId(rootElement))
                    .Match(
                        lobby => CreateJsonResponse(HttpStatusCode.Created, MapLobby(lobby)),
                        CreateFailureResponse),
                CreateFailureResponse));

    private AuthHttpResponse HandleLobbyJoin(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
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

    private AuthHttpResponse HandleLobbyClose(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _lobbyService
                    .CloseLobby(playerContext, ReadStringProperty(rootElement, InviteCodeFieldName))
                    .Match(
                        lobby => CreateJsonResponse(HttpStatusCode.OK, MapLobby(lobby)),
                        CreateFailureResponse),
                CreateFailureResponse));

    private AuthHttpResponse HandleRulesPresets(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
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

    private AuthHttpResponse HandleRulesReplace(AuthenticatedPlayerContext player, AuthHttpRequest request) =>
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

    private AuthHttpResponse HandleRulesSelect(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "POST", () =>
            ParseJsonObject(request.RequestBody).Match(
                rootElement => _ruleCatalog
                    .SelectRuleSet(new StartSelectingGameRulesCommand(playerContext, ResolveRuleSetId(rootElement)))
                    .Match(
                        readModel => CreateJsonResponse(HttpStatusCode.OK, MapReadModel(readModel)),
                        CreateFailureResponse),
                CreateFailureResponse));

    private AuthHttpResponse HandleRulesApprove(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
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

    private AuthHttpResponse HandleRulesUnapprove(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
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

    private AuthHttpResponse HandleRulesReadModel(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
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

    private AuthHttpResponse HandleMatchSnapshot(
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

    private AuthHttpResponse HandleMatchForfeit(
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

    private AuthHttpResponse HandleServerStats(AuthenticatedPlayerContext playerContext, AuthHttpRequest request) =>
        RequireMethod(request, "GET", () =>
        {
            IReadOnlyList<WorkerStatistics> workerStatistics = _workerPool.CollectStatistics();
            return CreateJsonResponse(
                HttpStatusCode.OK,
                new
                {
                    workerCount = workerStatistics.Count,
                    activeMatches = _matchRegistry.GetActiveMatches().Length,
                    totalMatches = _matchRegistry.GetAllMatches().Length,
                    queuedPlayers = _matchmakingPool.TotalQueuedPlayerCount,
                    serverTimeUtc = _timeProvider.GetUtcNow(),
                    workers = workerStatistics.Select(statistics => new
                    {
                        threadId = statistics.ThreadId,
                        gameCount = statistics.GameCount,
                        pendingInputMessages = statistics.PendingInputMessages,
                        totalQueuedCommandCount = statistics.TotalQueuedCommandCount
                    })
                });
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

    private static AuthHttpResponse RequireMethod(
        AuthHttpRequest request,
        string expectedMethod,
        Func<AuthHttpResponse> handler) =>
        string.Equals(request.HttpMethod, expectedMethod, StringComparison.OrdinalIgnoreCase)
            ? handler()
            : CreateJsonResponse(
                HttpStatusCode.MethodNotAllowed,
                new { errorCode = "MethodNotAllowed", message = $"HTTP method must be {expectedMethod}." });

    private static AuthHttpResponse CreateFailureResponse(PregameFailure failure)
    {
        HttpStatusCode statusCode = StatusCodesByError.GetValueOrDefault(
            failure.ErrorCode,
            HttpStatusCode.UnprocessableEntity);
        return CreateJsonResponse(
            statusCode,
            new { errorCode = failure.ErrorCode.ToString(), message = failure.Message });
    }

    private static AuthHttpResponse CreateJsonResponse(HttpStatusCode statusCode, object payload) =>
        new(
            statusCode,
            JsonSerializer.Serialize(payload, SerializerOptions),
            "application/json",
            new Dictionary<string, string> { ["Cache-Control"] = "no-store" });

    private static PregameResult<JsonElement> ParseJsonObject(string requestBody)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(string.IsNullOrWhiteSpace(requestBody) ? "{}" : requestBody,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? PregameResult<JsonElement>.Success(document.RootElement.Clone())
                : PregameResult<JsonElement>.Fail(PregameErrorCode.InvalidRule, "Request body must be a JSON object.");
        }
        catch (JsonException)
        {
            return PregameResult<JsonElement>.Fail(PregameErrorCode.InvalidRule, "Request body must be valid JSON.");
        }
    }

    private GameRuleSetId ResolveRuleSetId(JsonElement rootElement)
    {
        string rawRuleSetId = ReadStringProperty(rootElement, RuleSetIdFieldName);
        return string.IsNullOrWhiteSpace(rawRuleSetId)
            ? new GameRuleSetId(_ruleCatalog.GetPresets()[0].RuleSetId.Value)
            : new GameRuleSetId(rawRuleSetId.Trim());
    }

    private static string ReadStringProperty(JsonElement rootElement, string propertyName) =>
        rootElement.TryGetProperty(propertyName, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? string.Empty
            : string.Empty;

    private static bool ReadBooleanProperty(JsonElement rootElement, string propertyName) =>
        rootElement.TryGetProperty(propertyName, out JsonElement element)
        && (element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.False)
        && element.GetBoolean();

    private static string? ReadQueryParameter(string? queryString, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(queryString))
        {
            return null;
        }

        string trimmed = queryString.TrimStart('?');
        string prefix = $"{parameterName}=";
        string? segment = trimmed
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(part => part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return segment is null ? null : Uri.UnescapeDataString(segment[prefix.Length..]);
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

    private static string ExtractMatchIdSegment(string normalizedPath, string suffix)
    {
        int startIndex = PregameHttpRoutes.MatchesPrefix.Length;
        int length = normalizedPath.Length - startIndex - suffix.Length;
        return length > 0 ? normalizedPath.Substring(startIndex, length) : string.Empty;
    }
}
