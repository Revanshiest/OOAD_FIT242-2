namespace GameServer.Endpoint;

using System.Text.Json;
using GameServer.Messaging;
using GameServer.Routing;

public enum EndpointRejectionReason
{
    MalformedMessage = 0,
    AuthenticationFailed = 1,
    WorkerQueueFull = 2,
    RateLimited = 3,
    PayloadTooLarge = 4,
    ServerStopping = 5,
    ForbiddenCommand = 6,
    ServerUnavailable = 7
}
