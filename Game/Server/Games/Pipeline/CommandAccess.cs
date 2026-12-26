using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Auth.Domain;
using GameServer.Messaging;

namespace GameServer.Games.Pipeline;

public sealed record PlayerAction(PlayerId Player, JsonElement Arguments);

public interface ICommandAccess
{
    bool IsAllowed(PlayerAction action, IReadOnlyGameScope? scope);
    ICommand Bind(PlayerAction action, IScope scope, Func<JsonElement, ICommand> create);
}

public sealed class OwnedItemAccess : ICommandAccess
{
    public bool IsAllowed(PlayerAction action, IReadOnlyGameScope? scope)
    {
        var item = ReadTarget(action.Arguments);
        return !string.IsNullOrWhiteSpace(item) && (scope is null || !scope.Contains(item)
            || GameItemOwnershipPolicy.IsOwnedBy(scope.GetItem(item), action.Player));
    }

    public ICommand Bind(PlayerAction action, IScope scope, Func<JsonElement, ICommand> create) =>
        new AuthorizedGameItemCommand(scope, ReadTarget(action.Arguments)
            ?? throw new ArgumentException("Item identifier required."), action.Player, create(action.Arguments));

    private static string? ReadTarget(JsonElement arguments) =>
        arguments.TryGetProperty("itemId", out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString() : null;
}

public sealed class CreateOwnedItemAccess : ICommandAccess
{
    public bool IsAllowed(PlayerAction action, IReadOnlyGameScope? scope) =>
        !action.Arguments.TryGetProperty("owner", out var owner)
        || (owner.ValueKind == JsonValueKind.String && PlayerId.TryCreate(owner.GetString())
            .Match(player => player == action.Player, _ => false));

    public ICommand Bind(PlayerAction action, IScope scope, Func<JsonElement, ICommand> create)
    {
        if (!IsAllowed(action, scope))
        {
            throw new UnauthorizedAccessException("Owner does not match the authenticated player.");
        }

        var arguments = action.Arguments.Deserialize<JsonObject>() ?? throw new ArgumentException("Object required.");
        arguments["owner"] = action.Player.Value;
        return create(JsonSerializer.SerializeToElement(arguments));
    }
}

public sealed class CommandPermissions
{
    private ImmutableDictionary<string, ICommandAccess> _policies = ImmutableDictionary<string, ICommandAccess>.Empty
        .Add(ServerCommandNames.CreateItem, new CreateOwnedItemAccess())
        .Add(ServerCommandNames.Move, new OwnedItemAccess());

    public ICommandAccess? Find(string name) => _policies.GetValueOrDefault(name);

    internal void Register(string name, ICommandAccess policy) =>
        ImmutableInterlocked.Update(ref _policies, policies => policies.Add(name, policy));
}
