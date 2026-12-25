using System.Collections.Concurrent;
using System.Text.Json;

namespace GameServer.Workers;

using Game;
using GameServer.Auth.Domain;
using GameServer.Combat;
using global::Game.IoC;
using GameServer.Games.Pipeline;
using GameServer.Messaging;
using Game = GameServer.Games.Game;

public sealed class JsonServerCommandDeserializer : IServerCommandDeserializer
{
    private const string ItemIdArgumentName = "itemId";
    private const string TypeArgumentName = "type";
    private const string PositionArgumentName = "position";
    private const string SpeedArgumentName = "speed";
    private const string OwnerArgumentName = "owner";
    public const int MaxCoordinateMagnitude = 100000;
    public const int MaxSpeedMagnitude = 10000;

    private readonly ConcurrentDictionary<string, Func<JsonElement, Game, ICommand>> _commandFactories;
    private readonly TimeProvider _timeProvider;

    public JsonServerCommandDeserializer()
        : this(TimeProvider.System, null)
    {
    }

    public JsonServerCommandDeserializer(TimeProvider timeProvider)
        : this(timeProvider, null)
    {
    }

    public JsonServerCommandDeserializer(
        TimeProvider timeProvider,
        IReadOnlyDictionary<string, Func<JsonElement, Game, ICommand>>? customFactories)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;
        _commandFactories = new ConcurrentDictionary<string, Func<JsonElement, Game, ICommand>>
        {
            [ServerCommandNames.CreateItem] = BuildCreateItemCommand,
            [ServerCommandNames.Move] = BuildMoveItemCommand,
            [ServerCommandNames.Suspend] = (_, targetGame) => new SuspendGameCommand(targetGame, _timeProvider)
        };

        foreach (var customFactory in customFactories ?? Enumerable.Empty<KeyValuePair<string, Func<JsonElement, Game, ICommand>>>())
        {
            _commandFactories[customFactory.Key] = customFactory.Value;
        }
    }

    public void RegisterCommandFactory(string commandName, Func<JsonElement, Game, ICommand> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        ArgumentNullException.ThrowIfNull(factory);

        _commandFactories[commandName] = factory;
    }

    public ICommand Deserialize(InboundMessage message, Game targetGame)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(targetGame);

        using var argumentsDocument = JsonDocument.Parse(NormalizeCommandArguments(message.CommandArguments));
        var arguments = argumentsDocument.RootElement;

        if (argumentsDocument.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Command arguments must be a JSON object.", nameof(message));
        }

        if (!string.IsNullOrWhiteSpace(message.AuthenticatedPlayerId))
        {
            if (string.Equals(message.CommandName, ServerCommandNames.CreateItem, StringComparison.Ordinal))
            {
                return BuildOwnedCreateItemCommand(arguments, targetGame, message.AuthenticatedPlayerId);
            }

            if (string.Equals(message.CommandName, ServerCommandNames.Move, StringComparison.Ordinal))
            {
                return BuildOwnedMoveItemCommand(arguments, targetGame, message.AuthenticatedPlayerId);
            }
        }

        var factory = _commandFactories.GetValueOrDefault(message.CommandName);
        ICommand command = factory != null
            ? factory(arguments.Clone(), targetGame)
            : ResolveFallbackCommand(message, targetGame, arguments.Clone());

        return !string.IsNullOrWhiteSpace(message.AuthenticatedPlayerId)
            && CombatCommandNames.OwnedShipCommands.Contains(message.CommandName)
                ? new AuthorizedGameItemCommand(
                    targetGame.Scope,
                    ReadRequiredString(arguments, ItemIdArgumentName),
                    PlayerId.Parse(message.AuthenticatedPlayerId),
                    command)
                : command;
    }

    private static ICommand ResolveFallbackCommand(InboundMessage message, Game targetGame, JsonElement arguments)
    {
        var command = OptionalIocDependency.Resolve<ICommand>($"Server.Commands.{message.CommandName}", arguments, targetGame);
        if (command is not null)
        {
            return command;
        }

        var factory = OptionalIocDependency.Resolve<Func<JsonElement, Game, ICommand>>($"Server.CommandFactory.{message.CommandName}");
        return factory is not null
            ? factory(arguments, targetGame)
            : throw new ArgumentException($"Server command '{message.CommandName}' is not registered.", nameof(message));
    }

    private static string NormalizeCommandArguments(string commandArguments)
    {
        return string.IsNullOrWhiteSpace(commandArguments) ? "{}" : commandArguments;
    }

    private static ICommand BuildCreateItemCommand(JsonElement arguments, Game targetGame)
    {
        var specification = new GameItemCreationSpecification(
            ReadRequiredString(arguments, ItemIdArgumentName),
            ReadRequiredString(arguments, TypeArgumentName),
            ReadClampedVector(arguments.GetProperty(PositionArgumentName), MaxCoordinateMagnitude),
            ReadClampedVector(arguments.GetProperty(SpeedArgumentName), MaxSpeedMagnitude),
            ReadOptionalString(arguments, OwnerArgumentName));

        return OptionalIocDependency.Resolve<ICommand>("Games.CreateItem", targetGame.Scope, specification)
            ?? new CreateGameItemPipeline(targetGame.Scope, specification).Build();
    }

    private static ICommand BuildOwnedCreateItemCommand(JsonElement arguments, Game targetGame, string actorPlayerId)
    {
        string resolvedOwner = GameItemOwnershipPolicy.ResolveCreationOwner(
            actorPlayerId,
            ReadOptionalString(arguments, OwnerArgumentName));
        var specification = new GameItemCreationSpecification(
            ReadRequiredString(arguments, ItemIdArgumentName),
            ReadRequiredString(arguments, TypeArgumentName),
            ReadClampedVector(arguments.GetProperty(PositionArgumentName), MaxCoordinateMagnitude),
            ReadClampedVector(arguments.GetProperty(SpeedArgumentName), MaxSpeedMagnitude),
            resolvedOwner);

        return OptionalIocDependency.Resolve<ICommand>("Games.CreateItem", targetGame.Scope, specification)
            ?? new CreateGameItemPipeline(targetGame.Scope, specification).Build();
    }

    private static ICommand BuildMoveItemCommand(JsonElement arguments, Game targetGame)
    {
        return new MoveGameItemCommand(targetGame.Scope, ReadRequiredString(arguments, ItemIdArgumentName));
    }

    private static ICommand BuildOwnedMoveItemCommand(JsonElement arguments, Game targetGame, string actorPlayerId)
    {
        string itemId = ReadRequiredString(arguments, ItemIdArgumentName);
        var moveCommand = new MoveGameItemCommand(targetGame.Scope, itemId);
        return new AuthorizedGameItemCommand(targetGame.Scope, itemId, PlayerId.Parse(actorPlayerId), moveCommand);
    }

    private static string? ReadOptionalString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out JsonElement propertyElement) && propertyElement.ValueKind == JsonValueKind.String
            ? propertyElement.GetString()
            : null;

    private static string ReadRequiredString(JsonElement element, string propertyName)
    {
        return element.GetProperty(propertyName).GetString()
            ?? throw new ArgumentException($"Argument '{propertyName}' must be a string.");
    }

    private static Vector ReadClampedVector(JsonElement arrayElement, int maxMagnitude)
    {
        return new Vector(arrayElement
            .EnumerateArray()
            .Select(element => Math.Clamp(element.GetInt32(), -maxMagnitude, maxMagnitude))
            .ToArray());
    }
}
