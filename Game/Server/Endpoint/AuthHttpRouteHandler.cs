using System.Collections.Frozen;
using System.Net;
using System.Text.Json;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;

namespace GameServer.Endpoint;

public sealed class AuthHttpRouteHandler : IHttpRequestHandler
{
    private const string BearerPrefix = "Bearer ";
    private const string PlayerIdFieldName = "playerId";
    private const string EmailFieldName = "email";
    private const string IdentifierFieldName = "identifier";
    private const string PasswordFieldName = "password";
    private const string ChallengeIdFieldName = "challengeId";
    private const string CodeFieldName = "code";
    private const string AccessTokenFieldName = "accessToken";
    private const string AuthorizationHeaderName = "Authorization";
    private const string MalformedRequestCode = "MalformedRequest";
    private const string UnsupportedMethodCode = "MethodNotAllowed";
    private const string RouteNotFoundCode = "RouteNotFound";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private static readonly FrozenDictionary<AuthErrorCode, HttpStatusCode> StatusCodesByError =
        new Dictionary<AuthErrorCode, HttpStatusCode>
        {
            [AuthErrorCode.InvalidPlayerId] = HttpStatusCode.UnprocessableEntity,
            [AuthErrorCode.InvalidEmail] = HttpStatusCode.UnprocessableEntity,
            [AuthErrorCode.InvalidPassword] = HttpStatusCode.UnprocessableEntity,
            [AuthErrorCode.InvalidVerificationCode] = HttpStatusCode.UnprocessableEntity,
            [AuthErrorCode.InvalidCredentials] = HttpStatusCode.Unauthorized,
            [AuthErrorCode.PlayerIdAlreadyExists] = HttpStatusCode.Conflict,
            [AuthErrorCode.EmailAlreadyExists] = HttpStatusCode.Conflict,
            [AuthErrorCode.AccountNotFound] = HttpStatusCode.NotFound,
            [AuthErrorCode.ChallengeNotFound] = HttpStatusCode.NotFound,
            [AuthErrorCode.ChallengeExpired] = HttpStatusCode.Gone,
            [AuthErrorCode.ChallengeAlreadyUsed] = HttpStatusCode.Conflict,
            [AuthErrorCode.ChallengeAttemptsExhausted] = HttpStatusCode.TooManyRequests,
            [AuthErrorCode.ResendCooldownActive] = HttpStatusCode.TooManyRequests,
            [AuthErrorCode.DeliveryUnconfirmed] = HttpStatusCode.BadGateway,
            [AuthErrorCode.MailDeliveryFailed] = HttpStatusCode.BadGateway,
            [AuthErrorCode.MailDeliveryTimedOut] = HttpStatusCode.GatewayTimeout,
            [AuthErrorCode.InvalidSessionToken] = HttpStatusCode.Unauthorized,
            [AuthErrorCode.SessionNotFound] = HttpStatusCode.Unauthorized,
            [AuthErrorCode.SessionExpired] = HttpStatusCode.Unauthorized,
            [AuthErrorCode.SessionRevoked] = HttpStatusCode.Unauthorized
        }.ToFrozenDictionary();

    private readonly AuthApplicationService _authService;
    private readonly FrozenDictionary<string, Func<AuthHttpRequest, CancellationToken, Task<AuthHttpResponse>>> _routeHandlers;

    public AuthHttpRouteHandler(AuthApplicationService authService)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _routeHandlers = new Dictionary<string, Func<AuthHttpRequest, CancellationToken, Task<AuthHttpResponse>>>(StringComparer.OrdinalIgnoreCase)
        {
            [AuthHttpRoutes.RegisterPath] = HandleRegisterAsync,
            [AuthHttpRoutes.LoginPath] = HandleLoginAsync,
            [AuthHttpRoutes.VerifyPath] = HandleVerifyAsync,
            [AuthHttpRoutes.LogoutPath] = HandleLogoutAsync,
            [AuthHttpRoutes.LobbyStatusPath] = HandleLobbyStatusAsync
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public bool CanHandle(string path) => _routeHandlers.ContainsKey(NormalizePath(path));

    public Task<AuthHttpResponse> HandleAsync(AuthHttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Func<AuthHttpRequest, CancellationToken, Task<AuthHttpResponse>> handler =
            _routeHandlers.GetValueOrDefault(NormalizePath(request.Path), HandleUnknownRouteAsync);

        return handler(request, cancellationToken);
    }

    private Task<AuthHttpResponse> HandleRegisterAsync(AuthHttpRequest request, CancellationToken cancellationToken) =>
        RequireHttpMethod(request, "POST", async () =>
        {
            AuthResult<JsonElement> parsedBody = ParseJsonObject(request.RequestBody);
            return await parsedBody.Match(
                async rootElement =>
                {
                    CreateAccountCommand command = new(
                        ReadStringProperty(rootElement, PlayerIdFieldName),
                        ReadStringProperty(rootElement, EmailFieldName),
                        ReadStringProperty(rootElement, PasswordFieldName));
                    AuthResult<VerificationChallengeIssuedResult> result = await _authService
                        .CreateAccountAsync(command, cancellationToken)
                        .ConfigureAwait(false);
                    return FormatChallengeIssuedResponse(result);
                },
                failure => Task.FromResult(CreateMalformedResponse(failure.Message))).ConfigureAwait(false);
        });

    private Task<AuthHttpResponse> HandleLoginAsync(AuthHttpRequest request, CancellationToken cancellationToken) =>
        RequireHttpMethod(request, "POST", () =>
        {
            AuthResult<JsonElement> parsedBody = ParseJsonObject(request.RequestBody);
            AuthHttpResponse response = parsedBody.Match(
                rootElement => FormatAuthenticationCompletedResponse(
                    _authService.LoginAccount(
                        new LoginAccountCommand(
                            ReadLoginIdentifier(rootElement),
                            ReadStringProperty(rootElement, PasswordFieldName)))),
                failure => CreateMalformedResponse(failure.Message));

            return Task.FromResult(response);
        });

    private Task<AuthHttpResponse> HandleVerifyAsync(AuthHttpRequest request, CancellationToken cancellationToken) =>
        RequireHttpMethod(request, "POST", () =>
        {
            AuthResult<JsonElement> parsedBody = ParseJsonObject(request.RequestBody);
            AuthHttpResponse response = parsedBody.Match(
                rootElement => FormatAuthenticationCompletedResponse(
                    VerificationChallengeId
                        .TryParse(ReadStringProperty(rootElement, ChallengeIdFieldName))
                        .Map(challengeId => new ConfirmVerificationCodeCommand(
                            challengeId,
                            ReadStringProperty(rootElement, CodeFieldName)))
                        .Bind(_authService.ConfirmVerificationCode)),
                failure => CreateMalformedResponse(failure.Message));

            return Task.FromResult(response);
        });

    private Task<AuthHttpResponse> HandleLogoutAsync(AuthHttpRequest request, CancellationToken cancellationToken) =>
        RequireHttpMethod(request, "POST", () =>
        {
            string accessToken = ExtractBearerToken(request.AuthorizationHeader)
                .GetValueOrDefault(ReadAccessTokenFromBody(request.RequestBody));

            AuthHttpResponse response = _authService
                .RevokeSession(new RevokeSessionCommand(accessToken))
                .Match(
                    _ => CreateJsonResponse(HttpStatusCode.OK, new { revoked = true }),
                    CreateFailureResponse);

            return Task.FromResult(response);
        });

    private Task<AuthHttpResponse> HandleLobbyStatusAsync(AuthHttpRequest request, CancellationToken cancellationToken) =>
        RequireHttpMethod(request, "GET", () =>
        {
            string accessToken = ExtractBearerToken(request.AuthorizationHeader).GetValueOrDefault(string.Empty);

            AuthHttpResponse response = _authService
                .GetLobbyStatus(accessToken)
                .Match(
                    status => CreateJsonResponse(
                        HttpStatusCode.OK,
                        new
                        {
                            playerId = status.PlayerId.Value,
                            sessionId = status.SessionId.Value,
                            enteredAtUtc = status.EnteredAtUtc,
                            sessionExpiresAtUtc = status.SessionExpiresAtUtc,
                            status = status.Status.ToString()
                        }),
                    CreateFailureResponse);

            return Task.FromResult(response);
        });

    private static Task<AuthHttpResponse> HandleUnknownRouteAsync(
        AuthHttpRequest request,
        CancellationToken cancellationToken) =>
        Task.FromResult(
            CreateJsonResponse(
                HttpStatusCode.NotFound,
                new { errorCode = RouteNotFoundCode, message = "Requested route was not found." }));

    private static Task<AuthHttpResponse> RequireHttpMethod(
        AuthHttpRequest request,
        string expectedMethod,
        Func<Task<AuthHttpResponse>> executeHandler) =>
        string.Equals(request.HttpMethod, expectedMethod, StringComparison.OrdinalIgnoreCase)
            ? executeHandler()
            : Task.FromResult(
                CreateJsonResponse(
                    HttpStatusCode.MethodNotAllowed,
                    new { errorCode = UnsupportedMethodCode, message = $"HTTP method must be {expectedMethod}." }));

    private static AuthHttpResponse FormatChallengeIssuedResponse(
        AuthResult<VerificationChallengeIssuedResult> result) =>
        result.Match(
            issued => CreateJsonResponse(
                HttpStatusCode.Accepted,
                new
                {
                    challengeId = issued.ChallengeId.Value,
                    playerId = issued.PlayerId.Value,
                    flowType = issued.FlowType.ToString(),
                    codeLength = issued.CodeLength,
                    expiresAtUtc = issued.ExpiresAtUtc
                }),
            CreateFailureResponse);

    private static AuthHttpResponse FormatAuthenticationCompletedResponse(
        AuthResult<AuthenticationCompletedResult> result) =>
        result.Match(
            completed => CreateJsonResponse(
                HttpStatusCode.OK,
                new
                {
                    playerId = completed.Session.PlayerId.Value,
                    sessionId = completed.Session.SessionId.Value,
                    accessToken = completed.Session.AccessToken,
                    issuedAtUtc = completed.Session.IssuedAtUtc,
                    expiresAtUtc = completed.Session.ExpiresAtUtc,
                    flowType = completed.FlowType.ToString(),
                    lobbyEnteredAtUtc = completed.LobbyEntry.EnteredAtUtc
                }),
            CreateFailureResponse);

    private static AuthHttpResponse CreateMalformedResponse(string message) =>
        CreateJsonResponse(
            HttpStatusCode.BadRequest,
            new
            {
                errorCode = MalformedRequestCode,
                message
            });

    private static AuthHttpResponse CreateFailureResponse(AuthFailure failure)
    {
        HttpStatusCode statusCode = StatusCodesByError.GetValueOrDefault(
            failure.ErrorCode,
            HttpStatusCode.UnprocessableEntity);

        return CreateJsonResponse(
            statusCode,
            new
            {
                errorCode = failure.ErrorCode.ToString(),
                message = failure.Message
            });
    }

    private static AuthHttpResponse CreateJsonResponse(HttpStatusCode statusCode, object payload) =>
        new(statusCode, JsonSerializer.Serialize(payload, SerializerOptions));

    private static AuthResult<JsonElement> ParseJsonObject(string requestBody)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(string.IsNullOrWhiteSpace(requestBody) ? "{}" : requestBody);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? AuthResult<JsonElement>.Success(document.RootElement.Clone())
                : AuthResult<JsonElement>.Fail(AuthErrorCode.InvalidVerificationCode, "Request body must be a JSON object.");
        }
        catch (JsonException)
        {
            return AuthResult<JsonElement>.Fail(AuthErrorCode.InvalidVerificationCode, "Request body must be valid JSON.");
        }
    }

    private static string ReadStringProperty(JsonElement rootElement, string propertyName) =>
        rootElement.TryGetProperty(propertyName, out JsonElement propertyElement) && propertyElement.ValueKind == JsonValueKind.String
            ? propertyElement.GetString() ?? string.Empty
            : string.Empty;

    private static string ReadLoginIdentifier(JsonElement rootElement) =>
        new[] { IdentifierFieldName, PlayerIdFieldName, EmailFieldName }
            .Select(fieldName => ReadStringProperty(rootElement, fieldName))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
        ?? string.Empty;

    private static string ReadAccessTokenFromBody(string requestBody) =>
        ParseJsonObject(requestBody).Match(
            rootElement => ReadStringProperty(rootElement, AccessTokenFieldName),
            _ => string.Empty);

    public static string AuthorizationHeaderKey => AuthorizationHeaderName;

    private static Option<string> ExtractBearerToken(string? authorizationHeader)
    {
        string normalizedHeader = (authorizationHeader ?? string.Empty).Trim();
        return normalizedHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)
            ? Option<string>.Some(normalizedHeader[BearerPrefix.Length..].Trim())
            : Option<string>.None;
    }

    private static string NormalizePath(string? path)
    {
        string trimmedPath = (path ?? string.Empty).Trim();
        return trimmedPath.Length > 1 ? trimmedPath.TrimEnd('/') : trimmedPath;
    }
}
