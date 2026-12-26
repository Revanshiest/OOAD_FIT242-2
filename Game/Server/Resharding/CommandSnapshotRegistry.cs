using System.Text.Json;
using System.Text.Json.Nodes;
using Game.Commands;
using GameServer.Auth.Domain;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Messaging;
using GameServer.Workers;
using Vector = global::Game.Vector;

namespace GameServer.Resharding;

using Game = GameServer.Games.Game;

public sealed class CommandSnapshotRegistry
{
    private readonly object _sync = new();
    private readonly Dictionary<Type, Func<ICommand, string>> _writers = new();
    private readonly Dictionary<string, Func<JsonElement, Game, IScope, ICommand>> _readers = new();
    private readonly TimeProvider _timeProvider;

    public CommandSnapshotRegistry(TimeProvider? timeProvider = null, IServerCommandDeserializer? decoder = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        Register<EmptyCommand>(nameof(EmptyCommand), _ => new JsonObject(), (_, _, _) => new EmptyCommand());
        Register<MoveGameItemCommand>(ServerCommandNames.Move,
            command => new JsonObject { ["itemId"] = command.ItemId },
            (root, _, scope) => new MoveGameItemCommand(scope, ReadRequiredString(root, "itemId")));
        Register<SuspendGameCommand>(ServerCommandNames.Suspend,
            command => new JsonObject { ["resumeRequested"] = command.ResumeRequested },
            (root, game, _) => RestoreSuspendCommand(root, game));
        Register<RegisteredAction>("registered-action.v1", command => command.Capture(),
            (root, game, _) => RegisteredAction.Restore(root, game, decoder));
        Register<AuthorizedGameItemCommand>("owned-action.v1",
            command => new JsonObject
            {
                ["itemId"] = command.ItemId,
                ["player"] = command.ActorPlayerId.Value,
                ["action"] = Serialize(command.Action)
            },
            (root, game, scope) => new AuthorizedGameItemCommand(scope, ReadRequiredString(root, "itemId"),
                PlayerId.Parse(ReadRequiredString(root, "player")), Restore(ReadRequiredString(root, "action"), game, scope)));
        Register<CreateGameItemMacroCommand>(ServerCommandNames.CreateItem, WriteCreateItem, RestoreCreateItemCommand);
    }

    public void Register<TCommand>(string name, Func<TCommand, JsonObject> write,
        Func<JsonElement, Game, IScope, TCommand> read) where TCommand : class, ICommand
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(read);
        lock (_sync)
        {
            if (_writers.ContainsKey(typeof(TCommand)) || _readers.ContainsKey(name))
            {
                throw new InvalidOperationException($"Snapshot command already registered: name={name}, type={typeof(TCommand)}.");
            }

            _writers.Add(typeof(TCommand), command =>
            {
                JsonObject descriptor = write((TCommand)command).DeepClone().AsObject();
                descriptor.Add("command", name);
                return descriptor.ToJsonString();
            });
            _readers.Add(name, read);
        }
    }

    internal string Serialize(ICommand command)
    {
        Func<ICommand, string>? writer;
        lock (_sync)
        {
            writer = _writers.GetValueOrDefault(command.GetType());
        }

        return writer?.Invoke(command) ?? throw new InvalidOperationException(
            $"Snapshot writer is missing: commandType={command.GetType().FullName}.");
    }

    internal ICommand Restore(string descriptor, Game game, IScope scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor);
        if (descriptor == nameof(EmptyCommand))
        {
            return new EmptyCommand();
        }

        using var document = JsonDocument.Parse(descriptor);
        var root = document.RootElement;
        var name = ReadRequiredString(root, "command");
        Func<JsonElement, Game, IScope, ICommand>? reader;
        lock (_sync)
        {
            reader = _readers.GetValueOrDefault(name);
        }

        return reader?.Invoke(root.Clone(), game, scope)
            ?? throw new InvalidOperationException($"Snapshot reader is missing: commandName={name}.");
    }

    private static JsonObject WriteCreateItem(CreateGameItemMacroCommand command)
    {
        var specification = command.Specification;
        return new JsonObject
        {
            ["itemId"] = specification.ItemId,
            ["owner"] = specification.OwnerPlayerId,
            ["type"] = specification.DomainType,
            ["position"] = JsonSerializer.SerializeToNode(specification.Position.Coordinates),
            ["speed"] = JsonSerializer.SerializeToNode(specification.Speed.Coordinates)
        };
    }

    private SuspendGameCommand RestoreSuspendCommand(JsonElement root, Game game)
    {
        var command = new SuspendGameCommand(game, _timeProvider);
        if (root.TryGetProperty("resumeRequested", out var resumeRequested) && resumeRequested.ValueKind == JsonValueKind.True)
        {
            command.RequestResume();
        }

        return command;
    }

    private static CreateGameItemMacroCommand RestoreCreateItemCommand(JsonElement root, Game _, IScope targetScope)
    {
        var itemId = ReadRequiredString(root, "itemId");
        var type = ReadRequiredString(root, "type");

        var positionArray = root.TryGetProperty("position", out var positionElement) && positionElement.ValueKind == JsonValueKind.Array
            ? positionElement.EnumerateArray().Select(coordinate => coordinate.GetInt32()).ToArray()
            : [0, 0];

        var speedArray = root.TryGetProperty("speed", out var speedElement) && speedElement.ValueKind == JsonValueKind.Array
            ? speedElement.EnumerateArray().Select(coordinate => coordinate.GetInt32()).ToArray()
            : [0, 0];

        var specification = new GameItemCreationSpecification(
            itemId,
            type,
            new Vector(positionArray),
            new Vector(speedArray),
            root.TryGetProperty("owner", out var owner) ? owner.GetString() : null);

        return new CreateGameItemMacroCommand(targetScope, specification);
    }

    private static string ReadRequiredString(JsonElement root, string fieldName) =>
        root.GetProperty(fieldName).GetString() ?? throw new JsonException($"Snapshot field is required: field={fieldName}.");
}
