using System.Globalization;
using System.Text;
using System.Text.Json;
using GameServer.Games;

namespace GameServer.Resharding;

public sealed class JsonServerSnapshotCodec : ISnapshotCodec
{
    private const string GameIdFieldName = "gameId";
    private const string PriorityFieldName = "priority";
    private const string ItemsFieldName = "items";
    private const string ItemIdFieldName = "itemId";
    private const string PropertiesFieldName = "properties";
    private const string QueuedCommandsFieldName = "queuedCommands";
    private const string AwaitingSinceFieldName = "awaitingSince";

    private readonly Dictionary<string, GamePriority> _priorityNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(GamePriority.High)] = GamePriority.High,
        [nameof(GamePriority.Normal)] = GamePriority.Normal
    };

    private readonly Dictionary<int, GamePriority> _priorityCodes = new()
    {
        [0] = GamePriority.High,
        [1] = GamePriority.Normal
    };

    public string Serialize(GameSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        using var memoryStream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(memoryStream))
        {
            WriteSnapshot(writer, snapshot);
        }

        return Encoding.UTF8.GetString(memoryStream.ToArray());
    }

    public GameSnapshot Deserialize(string payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        using var document = JsonDocument.Parse(payload);
        var payloadRoot = document.RootElement;

        var queuedCommands = payloadRoot.TryGetProperty(QueuedCommandsFieldName, out var commandArray) && commandArray.ValueKind == JsonValueKind.Array
            ? commandArray.EnumerateArray().Select(element => element.GetString()
                ?? throw new JsonException("Snapshot command must not be null.")).ToList()
            : [];
        var awaitingSince = payloadRoot.TryGetProperty(AwaitingSinceFieldName, out var awaitingElement)
            ? awaitingElement.GetDateTimeOffset()
            : (DateTimeOffset?)null;

        return new GameSnapshot(
            ReadRequiredString(payloadRoot, GameIdFieldName),
            ParsePriority(ReadRequiredString(payloadRoot, PriorityFieldName)),
            payloadRoot.GetProperty(ItemsFieldName)
                .EnumerateArray()
                .Select(ParseItemSnapshot)
                .ToList(),
            queuedCommands,
            awaitingSince);
    }

    private static void WriteSnapshot(Utf8JsonWriter writer, GameSnapshot snapshot)
    {
        writer.WriteStartObject();
        writer.WriteString(GameIdFieldName, snapshot.GameId);
        writer.WriteString(PriorityFieldName, snapshot.Priority.ToString());
        if (snapshot.AwaitingSince is { } awaitingSince)
        {
            writer.WriteString(AwaitingSinceFieldName, awaitingSince);
        }
        writer.WriteStartArray(ItemsFieldName);

        foreach (var item in snapshot.Items)
        {
            writer.WriteStartObject();
            writer.WriteString(ItemIdFieldName, item.ItemId);
            writer.WritePropertyName(PropertiesFieldName);
            writer.WriteRawValue(item.SerializedProperties);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        WriteQueuedCommandsIfAny(writer, snapshot.QueuedCommands);

        writer.WriteEndObject();
    }

    private static void WriteQueuedCommandsIfAny(Utf8JsonWriter writer, IReadOnlyList<string>? commands)
    {
        if (commands is not { Count: > 0 })
        {
            return;
        }

        writer.WriteStartArray(QueuedCommandsFieldName);
        foreach (var command in commands)
        {
            writer.WriteStringValue(command);
        }
        writer.WriteEndArray();
    }

    private static GameObjectSnapshot ParseItemSnapshot(JsonElement itemElement)
    {
        return new GameObjectSnapshot(
            ReadRequiredString(itemElement, ItemIdFieldName),
            itemElement.GetProperty(PropertiesFieldName).GetRawText());
    }

    private static string ReadRequiredString(JsonElement element, string fieldName)
    {
        return element.GetProperty(fieldName).GetString()
            ?? throw new ArgumentException($"Snapshot field '{fieldName}' must not be null.");
    }

    private GamePriority ParsePriority(string priorityString)
    {
        if (_priorityNames.TryGetValue(priorityString.Trim(), out var priority))
        {
            return priority;
        }

        if (int.TryParse(priorityString, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
            && _priorityCodes.TryGetValue(code, out priority))
        {
            return priority;
        }

        throw new ArgumentException($"Snapshot priority is invalid: priority={priorityString}.", nameof(priorityString));
    }
}
