using System.Text;
using System.Text.Json;

namespace GameServer.Endpoint;

using GameServer.Messaging;
using static GameServer.Endpoint.InboundMessageFields;

public sealed class InboundMessageParser : IMessageParser<InboundMessage>
{
    public const int MaxPayloadLengthBytes = 65536;
    public const int MaxIdentifierLength = 64;

    public InboundMessage Parse(string requestPayload)
    {
        ArgumentNullException.ThrowIfNull(requestPayload);

        if (Encoding.UTF8.GetByteCount(requestPayload) > MaxPayloadLengthBytes)
        {
            throw new PayloadTooLargeException(
                $"Request payload exceeds the maximum size of {MaxPayloadLengthBytes} bytes.",
                nameof(requestPayload));
        }

        using var requestDocument = JsonDocument.Parse(requestPayload);
        var requestRoot = requestDocument.RootElement;

        if (requestRoot.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Request payload must be a JSON object.", nameof(requestPayload));
        }

        var messageId = requestRoot.TryGetProperty(MessageIdFieldName, out var idElem) && idElem.ValueKind == JsonValueKind.String
            ? idElem.GetString()
            : null;

        var authToken = ReadOptionalString(requestRoot, AuthTokenFieldName);

        return new InboundMessage(
            ReadRequiredInt32(requestRoot, RoutingKeyFieldName),
            ReadRequiredIdentifier(requestRoot, GameIdFieldName),
            authToken,
            ReadRequiredIdentifier(requestRoot, CommandNameFieldName),
            ReadOptionalCommandArguments(requestRoot),
            messageId);
    }

    private static int ReadRequiredInt32(JsonElement requestRoot, string fieldName)
    {
        if (!requestRoot.TryGetProperty(fieldName, out var fieldElement) || fieldElement.ValueKind != JsonValueKind.Number)
        {
            throw new ArgumentException($"Request field '{fieldName}' is required and must be a number.");
        }

        return fieldElement.TryGetInt32(out var routingKey)
            ? routingKey
            : throw new ArgumentException($"Request field '{fieldName}' must fit into a 32-bit integer.");
    }

    private static string ReadRequiredString(JsonElement requestRoot, string fieldName)
    {
        if (!requestRoot.TryGetProperty(fieldName, out var fieldElement) || fieldElement.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException($"Request field '{fieldName}' is required and must be a string.");
        }

        return fieldElement.GetString()
            ?? throw new ArgumentException($"Request field '{fieldName}' must not be null.");
    }

    private static string ReadOptionalString(JsonElement requestRoot, string fieldName)
    {
        return requestRoot.TryGetProperty(fieldName, out var fieldElement) && fieldElement.ValueKind == JsonValueKind.String
            ? fieldElement.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string ReadRequiredIdentifier(JsonElement requestRoot, string fieldName)
    {
        var identifierValue = ReadRequiredString(requestRoot, fieldName);
        if (string.IsNullOrWhiteSpace(identifierValue) || identifierValue.Length > MaxIdentifierLength)
        {
            throw new ArgumentException($"Request field '{fieldName}' length must be within [1, {MaxIdentifierLength}].");
        }

        return identifierValue;
    }

    private static string ReadOptionalCommandArguments(JsonElement requestRoot)
    {
        return requestRoot.TryGetProperty(CommandArgumentsFieldName, out var argumentsElement)
            ? argumentsElement.GetRawText()
            : "{}";
    }
}
