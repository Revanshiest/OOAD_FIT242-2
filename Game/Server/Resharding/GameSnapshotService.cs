using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Vector = global::Game.Vector;
using Angle = global::Game.Angle;
using GameServer.Games;
namespace GameServer.Resharding;

using Game = GameServer.Games.Game;

public sealed class GameSnapshotService : IGameSnapshotService
{
    private readonly SnapshotCommandCodecRegistry _commandCodecs;

    public GameSnapshotService()
        : this(SnapshotCommandCodecRegistry.CreateDefault())
    {
    }

    public GameSnapshotService(SnapshotCommandCodecRegistry commandCodecs)
    {
        _commandCodecs = commandCodecs ?? throw new ArgumentNullException(nameof(commandCodecs));
    }

    private static readonly ConcurrentDictionary<Type, Action<Utf8JsonWriter, object>> ValueWriters = new()
    {
        [typeof(int)] = (writer, targetObject) => writer.WriteNumberValue((int)targetObject),
        [typeof(long)] = (writer, targetObject) => WriteTaggedValue(writer, "long", output => output.WriteNumberValue((long)targetObject)),
        [typeof(double)] = (writer, targetObject) => WriteTaggedValue(writer, "double", output => output.WriteNumberValue((double)targetObject)),
        [typeof(string)] = (writer, targetObject) => writer.WriteStringValue((string)targetObject),
        [typeof(bool)] = (writer, targetObject) => WriteTaggedValue(writer, "bool", output => output.WriteBooleanValue((bool)targetObject)),
        [typeof(Vector)] = (writer, targetObject) =>
        {
            writer.WriteStartArray();
            foreach (var coordinate in ((Vector)targetObject).Coordinates)
            {
                writer.WriteNumberValue(coordinate);
            }
            writer.WriteEndArray();
        },
        [typeof(Angle)] = (writer, targetObject) =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("__angleNumerator", ((Angle)targetObject).Numerator);
            writer.WriteEndObject();
        }
    };

    private static readonly ConcurrentDictionary<JsonValueKind, Func<JsonElement, object>> ValueRestorers = new()
    {
        [JsonValueKind.Array] = element => new Vector(element.EnumerateArray().Select(coordinate => coordinate.GetInt32()).ToArray()),
        [JsonValueKind.Object] = RestoreObjectProperty,
        [JsonValueKind.String] = element => element.GetString() ?? throw new ArgumentException("Snapshot string property must not be null."),
        [JsonValueKind.Number] = RestoreNumberProperty
    };

    private static readonly List<(Func<JsonElement, bool> Predicate, Func<JsonElement, object> Factory)> ObjectRules =
    [
        (element => element.TryGetProperty("__angleNumerator", out _), element => new Angle(element.GetProperty("__angleNumerator").GetInt32())),
        (element => HasValueTag(element, "bool"), element => element.GetProperty("val").GetBoolean()),
        (element => HasValueTag(element, "long"), element => element.GetProperty("val").GetInt64()),
        (element => HasValueTag(element, "double"), element => element.GetProperty("val").GetDouble())
    ];

    private static readonly Func<JsonElement, (bool Success, object Value)>[] NumberParsers =
    [
        element => (element.TryGetInt32(out var intValue), intValue),
        element => (element.TryGetInt64(out var longValue), longValue),
        element => (true, element.GetDouble())
    ];

    public static void RegisterValueWriter<T>(Action<Utf8JsonWriter, T> customWriter)
    {
        ValueWriters[typeof(T)] = (writer, targetObject) => customWriter(writer, (T)targetObject);
    }

    public static void RegisterObjectRestorer(Func<JsonElement, bool> predicate, Func<JsonElement, object> factory)
    {
        ObjectRules.Insert(0, (predicate, factory));
    }

    public GameSnapshot CaptureSnapshot(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);

        var itemSnapshots = new List<GameObjectSnapshot>();
        foreach (var itemId in game.Scope.ItemIds)
        {
            var item = game.Scope.GetItem(itemId);
            itemSnapshots.Add(new GameObjectSnapshot(itemId, SerializeItemProperties(item)));
        }

        var queuedCommands = game.CommandQueue.CopyPendingCommands().Select(_commandCodecs.Encode).ToArray();

        return new GameSnapshot(game.GameId, game.Priority, itemSnapshots, queuedCommands, game.AwaitStartedAt);
    }

    public Game RestoreGame(GameSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var restoredScope = new Scope();

        foreach (var itemSnapshot in snapshot.Items)
        {
            restoredScope.Register(itemSnapshot.ItemId, RestoreItem(itemSnapshot));
        }

        var restoredGame = new Game(snapshot.GameId, snapshot.Priority, restoredScope);
        if (snapshot.AwaitStartedAt is { } awaitStartedAt)
        {
            restoredGame.SuspendForExternalEvent(awaitStartedAt);
        }

        RestorePendingCommands(restoredGame, snapshot.QueuedCommands ?? []);
        return restoredGame;
    }

    public void RestorePendingCommands(Game game, IReadOnlyList<string> descriptors)
    {
        var commands = descriptors.Select(descriptor => _commandCodecs.Decode(descriptor, game)).ToArray();
        foreach (var command in commands)
        {
            game.CommandQueue.Enqueue(command);
        }
    }

    public static string SerializeItemProperties(IGameItem gameItem)
    {
        ArgumentNullException.ThrowIfNull(gameItem);

        using var propertiesStream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(propertiesStream))
        {
            writer.WriteStartObject();

            foreach (var propertyName in gameItem.PropertyNames)
            {
                writer.WritePropertyName(propertyName);
                WritePropertyValue(writer, gameItem.GetProperty(propertyName));
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(propertiesStream.ToArray());
    }

    public static void WritePropertyValue(Utf8JsonWriter writer, object propertyValue)
    {
        if (!ValueWriters.TryGetValue(propertyValue.GetType(), out var writeAction))
        {
            throw new NotSupportedException($"Snapshot property type '{propertyValue.GetType().Name}' is not supported.");
        }

        writeAction(writer, propertyValue);
    }

    private static void WriteTaggedValue(Utf8JsonWriter writer, string typeTag, Action<Utf8JsonWriter> writeValue)
    {
        writer.WriteStartObject();
        writer.WriteString("__type", typeTag);
        writer.WritePropertyName("val");
        writeValue(writer);
        writer.WriteEndObject();
    }

    private static bool HasValueTag(JsonElement element, string typeTag) =>
        element.TryGetProperty("__type", out var typeProperty) && typeProperty.ValueEquals(typeTag);

    public static GameItem RestoreItem(GameObjectSnapshot itemSnapshot)
    {
        ArgumentNullException.ThrowIfNull(itemSnapshot);

        var restoredItem = new GameItem();

        using var propertiesDocument = JsonDocument.Parse(itemSnapshot.SerializedProperties);

        foreach (var property in propertiesDocument.RootElement.EnumerateObject())
        {
            restoredItem.SetProperty(property.Name, RestorePropertyValue(property.Value));
        }

        return restoredItem;
    }

    public static object RestorePropertyValue(JsonElement propertyValue)
    {
        return ValueRestorers.TryGetValue(propertyValue.ValueKind, out var restorer)
            ? restorer(propertyValue)
            : throw new ArgumentException($"Snapshot property kind '{propertyValue.ValueKind}' is not supported.");
    }

    private static object RestoreObjectProperty(JsonElement element)
    {
        var matchedRule = ObjectRules.FirstOrDefault(rule => rule.Predicate(element));

        return matchedRule != default
            ? matchedRule.Factory(element)
            : element.GetRawText();
    }

    private static object RestoreNumberProperty(JsonElement element)
    {
        return NumberParsers
            .Select(parser => parser(element))
            .First(result => result.Success)
            .Value;
    }
}
