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

internal static class PregameResponses
{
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

    internal static AuthHttpResponse RequireMethod(
        AuthHttpRequest request,
        string expectedMethod,
        Func<AuthHttpResponse> handler) =>
        string.Equals(request.HttpMethod, expectedMethod, StringComparison.OrdinalIgnoreCase)
            ? handler()
            : CreateJsonResponse(
                HttpStatusCode.MethodNotAllowed,
                new { errorCode = "MethodNotAllowed", message = $"HTTP method must be {expectedMethod}." });

    internal static AuthHttpResponse CreateFailureResponse(PregameFailure failure)
    {
        HttpStatusCode statusCode = StatusCodesByError.GetValueOrDefault(
            failure.ErrorCode,
            HttpStatusCode.UnprocessableEntity);
        return CreateJsonResponse(
            statusCode,
            new { errorCode = failure.ErrorCode.ToString(), message = failure.Message });
    }

    internal static AuthHttpResponse CreateJsonResponse(HttpStatusCode statusCode, object payload) =>
        new(
            statusCode,
            JsonSerializer.Serialize(payload, SerializerOptions),
            "application/json",
            new Dictionary<string, string> { ["Cache-Control"] = "no-store" });

    internal static PregameResult<JsonElement> ParseJsonObject(string requestBody)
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

    internal static string ReadStringProperty(JsonElement rootElement, string propertyName) =>
        rootElement.TryGetProperty(propertyName, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? string.Empty
            : string.Empty;

    internal static bool ReadBooleanProperty(JsonElement rootElement, string propertyName) =>
        rootElement.TryGetProperty(propertyName, out JsonElement element)
        && (element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.False)
        && element.GetBoolean();

    internal static string? ReadQueryParameter(string? queryString, string parameterName)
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
}
