using System.Collections.Concurrent;
using System.Text.Json;

namespace GameServer.Workers;

using Game;
using GameServer.Auth.Domain;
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
    public CommandPermissions Permissions { get; } = new();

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

        var defaults = new Dictionary<string, Func<JsonElement, Game, ICommand>>
        {
            [ServerCommandNames.CreateItem] = BuildCreateItemCommand,
            [ServerCommandNames.Move] = BuildMoveItemCommand,
            [ServerCommandNames.Suspend] = (_, targetGame) => new SuspendGameCommand(targetGame, timeProvider)
        };
        _commandFactories = new(customFactories?.UnionBy(defaults, pair => pair.Key) ?? defaults);
    }

    public void RegisterPlayerAction(string name, ICommandAccess access, Func<JsonElement, Game, ICommand> factory,
        params string[] fields)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Permissions.Register(name, access);
        var allowed = fields.ToHashSet(StringComparer.Ordinal);
        RegisterCommandFactory(name, (arguments, game) =>
        {
            var values = arguments.EnumerateObject().Where(field => allowed.Contains(field.Name))
                .ToDictionary(field => field.Name, field => field.Value, StringComparer.Ordinal);
            var input = JsonSerializer.SerializeToElement(values);
            return new RegisteredAction(name, input, factory(input, game));
        });
    }

    public void RegisterServerAction(string name, Func<JsonElement, Game, ICommand> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (!ServerCommandNames.HasReservedPrefix(name))
        {
            throw new ArgumentException("Reserved command prefix required.", nameof(name));
        }

        RegisterCommandFactory(name, (arguments, game) => new RegisteredAction(name, arguments, factory(arguments, game)));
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

        var factory = _commandFactories.GetValueOrDefault(message.CommandName);
        ICommand Create(JsonElement data) => factory is null
            ? ResolveFallbackCommand(message, targetGame, data)
            : factory(data, targetGame);

        if (string.IsNullOrWhiteSpace(message.AuthenticatedPlayerId))
        {
            return Create(arguments.Clone());
        }

        var policy = Permissions.Find(message.CommandName)
            ?? throw new UnauthorizedAccessException("No player permission registered for this action.");
        var action = new PlayerAction(PlayerId.Parse(message.AuthenticatedPlayerId), arguments.Clone());
        return policy.Bind(action, targetGame.Scope, Create);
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

    private static ICommand BuildMoveItemCommand(JsonElement arguments, Game targetGame)
    {
        return new MoveGameItemCommand(targetGame.Scope, ReadRequiredString(arguments, ItemIdArgumentName));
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
