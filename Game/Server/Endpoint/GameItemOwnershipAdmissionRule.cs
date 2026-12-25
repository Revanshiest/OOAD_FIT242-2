using System.Text.Json;
using GameServer.Auth.Domain;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Messaging;

namespace GameServer.Endpoint;

public sealed class GameItemOwnershipAdmissionRule(Func<string, IReadOnlyGameScope?> resolveGameScope)
{
    private const string ItemIdArgumentName = "itemId";
    private const string OwnerArgumentName = "owner";

    private readonly Func<string, IReadOnlyGameScope?> _resolveGameScope =
        resolveGameScope ?? throw new ArgumentNullException(nameof(resolveGameScope));

    public EndpointRejectionReason? Evaluate(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return string.IsNullOrWhiteSpace(message.AuthenticatedPlayerId)
            ? null
            : EvaluateAuthenticatedMessage(message);
    }

    private EndpointRejectionReason? EvaluateAuthenticatedMessage(InboundMessage message)
    {
        bool isCreateItem = string.Equals(message.CommandName, ServerCommandNames.CreateItem, StringComparison.Ordinal);
        bool isOwnedTargetCommand = string.Equals(message.CommandName, ServerCommandNames.Move, StringComparison.Ordinal)
            || CombatCommandNames.OwnedShipCommands.Contains(message.CommandName);

        return isCreateItem
            ? CheckCreateItemOwnership(message)
            : isOwnedTargetCommand
                ? CheckMoveOwnership(message)
                : null;
    }

    private static EndpointRejectionReason? CheckCreateItemOwnership(InboundMessage message)
    {
        Option<string> requestedOwner = TryReadStringArgument(message.CommandArguments, OwnerArgumentName);
        return requestedOwner.Match(
            owner => IsMatchingOwner(message.AuthenticatedPlayerId!, owner)
                ? null
                : (EndpointRejectionReason?)EndpointRejectionReason.ForbiddenCommand,
            () => null);
    }

    private EndpointRejectionReason? CheckMoveOwnership(InboundMessage message)
    {
        Option<string> itemIdOption = TryReadStringArgument(message.CommandArguments, ItemIdArgumentName);
        return itemIdOption.Match(
            itemId => CheckExistingItemOwner(message.GameId, itemId, message.AuthenticatedPlayerId!),
            () => null);
    }

    private EndpointRejectionReason? CheckExistingItemOwner(string gameId, string itemId, string actorPlayerId)
    {
        IReadOnlyGameScope? scope = _resolveGameScope(gameId);
        bool itemVisible = scope is not null && scope.Contains(itemId);
        return !itemVisible
            ? null
            : GameItemOwnershipPolicy.IsOwnedBy(scope!.GetItem(itemId), PlayerId.Parse(actorPlayerId))
                ? null
                : EndpointRejectionReason.ForbiddenCommand;
    }

    private static bool IsMatchingOwner(string actorPlayerId, string requestedOwner) =>
        PlayerId.TryCreate(requestedOwner).Match(
            normalizedRequestedOwner => normalizedRequestedOwner == PlayerId.Parse(actorPlayerId),
            _ => false);

    private static Option<string> TryReadStringArgument(string commandArguments, string propertyName)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(string.IsNullOrWhiteSpace(commandArguments) ? "{}" : commandArguments);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(propertyName, out JsonElement element)
                && element.ValueKind == JsonValueKind.String
                ? Option<string>.Some(element.GetString() ?? string.Empty)
                : Option<string>.None;
        }
        catch (JsonException)
        {
            return Option<string>.None;
        }
    }
}
