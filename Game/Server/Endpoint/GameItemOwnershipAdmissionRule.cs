using System.Text.Json;
using GameServer.Auth.Domain;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Messaging;

namespace GameServer.Endpoint;

public sealed class GameItemOwnershipAdmissionRule(
    Func<string, IReadOnlyGameScope?> resolveGameScope,
    CommandPermissions? permissions = null)
{
    private readonly CommandPermissions _permissions = permissions ?? new();

    public EndpointRejectionReason? Evaluate(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrWhiteSpace(message.AuthenticatedPlayerId))
        {
            return null;
        }

        var policy = _permissions.Find(message.CommandName);
        if (policy is null)
        {
            return EndpointRejectionReason.ForbiddenCommand;
        }

        try
        {
            using var document = JsonDocument.Parse(message.CommandArguments);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return EndpointRejectionReason.MalformedMessage;
            }

            var action = new PlayerAction(PlayerId.Parse(message.AuthenticatedPlayerId), document.RootElement);
            return policy.IsAllowed(action, resolveGameScope(message.GameId)) ? null : EndpointRejectionReason.ForbiddenCommand;
        }
        catch (JsonException)
        {
            return EndpointRejectionReason.MalformedMessage;
        }
    }
}
