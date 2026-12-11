namespace GameServer.Endpoint;

internal static class InboundMessageFields
{
    public const string RoutingKeyFieldName = "key";
    public const string GameIdFieldName = "id";
    public const string AuthTokenFieldName = "token";
    public const string CommandNameFieldName = "command";
    public const string CommandArgumentsFieldName = "args";
    public const string MessageIdFieldName = "messageId";
}
