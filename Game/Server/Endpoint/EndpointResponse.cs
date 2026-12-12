namespace GameServer.Endpoint;

using System.Text.Json;
using GameServer.Messaging;
using GameServer.Routing;

public sealed record EndpointResponse
{
    public EndpointResponse(bool Accepted, int RoutingKey, EndpointRejectionReason? RejectionReason)
    {
        if (Accepted == RejectionReason.HasValue)
        {
            throw new ArgumentException("Rejection reason must be specified only for rejected messages.", nameof(RejectionReason));
        }

        this.Accepted = Accepted;
        this.RoutingKey = RoutingKey;
        this.RejectionReason = RejectionReason;
    }

    public bool Accepted { get; }
    public int RoutingKey { get; }
    public EndpointRejectionReason? RejectionReason { get; }
}
