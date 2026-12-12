namespace GameServer.Resharding;

using System.Text;
using System.Text.Json;
using GameServer.Games;
using GameServer.Workers;
using Game = GameServer.Games.Game;
using Vector = global::Game.Vector;
using Angle = global::Game.Angle;

public sealed class GameSnapshotService : IGameSnapshotService, IGameSnapshotMerger
{
    private readonly CommandSnapshotRegistry _commands;
    private readonly IGameScopeFactory _scopeFactory;
    private readonly SnapshotPropertyRegistry _properties = new();

    public GameSnapshotService(
        CommandSnapshotRegistry? commands = null,
        IGameScopeFactory? scopeFactory = null)
    {
        _commands = commands ?? new CommandSnapshotRegistry();
        _scopeFactory = scopeFactory ?? new DefaultGameScopeFactory();
    }

    public void RegisterProperty<T>(string name, Action<Utf8JsonWriter, T> write, Func<JsonElement, T> read)
        where T : notnull =>
        _properties.Register(name, write, read);

    public GameSnapshot CaptureSnapshot(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);

        var items = game.Scope.ItemIds.Select(itemId =>
            new GameObjectSnapshot(itemId, SerializeProperties(game.Scope.GetItem(itemId)))).ToArray();
        var commands = game.CommandQueue.CaptureCommands(_commands);
        return new GameSnapshot(game.GameId, game.Priority, items, commands, game.AwaitingSince);
    }

    public Game RestoreGame(GameSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var game = new Game(snapshot.GameId, snapshot.Priority, _scopeFactory.Create());
        MergeInto(game, snapshot);
        return game;
    }

    public void MergeInto(Game game, GameSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(snapshot);
        using var executionScope = GameExecutionScope.Enter(game.Scope.IocScope);

        var addedItems = new List<string>();
        try
        {
            foreach (var item in snapshot.Items)
            {
                if (game.Scope.Contains(item.ItemId))
                {
                    continue;
                }

                game.Scope.Register(item.ItemId, RestoreItem(item));
                addedItems.Add(item.ItemId);
            }

            var commands = (snapshot.QueuedCommands ?? [])
                .Select(descriptor => _commands.Restore(descriptor, game, game.Scope))
                .ToArray();
            game.CommandQueue.EnqueueRestoredCommands(commands);
        }
        catch
        {
            foreach (var itemId in addedItems)
            {
                game.Scope.Unregister(itemId);
            }

            throw;
        }

        if (snapshot.AwaitingSince is { } awaitingSince)
        {
            game.SuspendForExternalEvent(awaitingSince);
        }
    }

    private string SerializeProperties(IReadOnlyGameItem item)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var propertyName in item.PropertyNames)
            {
                writer.WritePropertyName(propertyName);
                _properties.Write(writer, item.GetProperty(propertyName));
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }

    private GameItem RestoreItem(GameObjectSnapshot snapshot)
    {
        using var document = JsonDocument.Parse(snapshot.SerializedProperties);
        var item = new GameItem();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            item.SetProperty(property.Name, _properties.Read(property.Value));
        }
        return item;
    }

    private sealed class SnapshotPropertyRegistry
    {
        private const string TypeField = "__type";
        private const string ValueField = "val";
        private const string AngleField = "__angleNumerator";
        private readonly object _sync = new();
        private readonly Dictionary<Type, Action<Utf8JsonWriter, object>> _writers = new()
        {
            [typeof(int)] = (writer, value) => writer.WriteNumberValue((int)value),
            [typeof(string)] = (writer, value) => writer.WriteStringValue((string)value),
            [typeof(Vector)] = (writer, value) => JsonSerializer.Serialize(writer, ((Vector)value).Coordinates),
            [typeof(Angle)] = (writer, value) =>
            {
                writer.WriteStartObject();
                writer.WriteNumber(AngleField, ((Angle)value).Numerator);
                writer.WriteEndObject();
            }
        };
        private readonly Dictionary<string, Func<JsonElement, object>> _readers = new(StringComparer.Ordinal);

        public SnapshotPropertyRegistry()
        {
            Register<long>("long", (writer, value) => writer.WriteNumberValue(value), element => element.GetInt64());
            Register<double>("double", (writer, value) => writer.WriteNumberValue(value), element => element.GetDouble());
            Register<bool>("bool", (writer, value) => writer.WriteBooleanValue(value), element => element.GetBoolean());
        }

        public void Register<T>(string name, Action<Utf8JsonWriter, T> write, Func<JsonElement, T> read)
            where T : notnull
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(write);
            ArgumentNullException.ThrowIfNull(read);

            lock (_sync)
            {
                if (_writers.ContainsKey(typeof(T)) || _readers.ContainsKey(name))
                {
                    throw new InvalidOperationException($"Snapshot property is already registered: name={name}, type={typeof(T)}.");
                }

                _writers.Add(typeof(T), (writer, value) =>
                {
                    writer.WriteStartObject();
                    writer.WriteString(TypeField, name);
                    writer.WritePropertyName(ValueField);
                    write(writer, (T)value);
                    writer.WriteEndObject();
                });
                _readers.Add(name, element => read(element));
            }
        }

        public void Write(Utf8JsonWriter writer, object value)
        {
            Action<Utf8JsonWriter, object> write;
            lock (_sync)
            {
                write = _writers.GetValueOrDefault(value.GetType())
                    ?? throw new InvalidOperationException($"Snapshot property writer is missing: type={value.GetType().FullName}.");
            }

            write(writer, value);
        }

        public object Read(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Array => new Vector(element.EnumerateArray().Select(value => value.GetInt32()).ToArray()),
            JsonValueKind.Object => ReadObject(element),
            JsonValueKind.String => element.GetString() ?? throw new JsonException("Snapshot property string must not be null."),
            JsonValueKind.Number => ReadLegacyNumber(element),
            _ => throw new JsonException($"Snapshot property kind is unsupported: kind={element.ValueKind}.")
        };

        private object ReadObject(JsonElement element)
        {
            if (element.TryGetProperty(AngleField, out var numerator))
            {
                return new Angle(numerator.GetInt32());
            }

            var typeName = element.GetProperty(TypeField).GetString() ?? throw new JsonException("Snapshot property type is required.");
            Func<JsonElement, object> read;
            lock (_sync)
            {
                read = _readers.GetValueOrDefault(typeName)
                    ?? throw new JsonException($"Snapshot property reader is missing: type={typeName}.");
            }

            return read(element.GetProperty(ValueField).Clone());
        }

        private static object ReadLegacyNumber(JsonElement value)
        {
            if (value.TryGetInt32(out var integer))
            {
                return integer;
            }

            if (value.TryGetInt64(out var longInteger))
            {
                return longInteger;
            }

            return value.GetDouble();
        }
    }
}
