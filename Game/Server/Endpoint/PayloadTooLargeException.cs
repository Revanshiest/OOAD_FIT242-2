namespace GameServer.Endpoint;

using System.Text.Json;
using GameServer.Messaging;
using GameServer.Routing;

public sealed class PayloadTooLargeException : ArgumentException
{
    public PayloadTooLargeException(string message, string paramName)
        : base(message, paramName)
    {
    }
}
