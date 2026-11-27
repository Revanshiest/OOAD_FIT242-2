namespace GameServer.Resharding;

using System.Buffers;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using Game.Commands;
using GameServer.Games.Pipeline;
using GameServer.Messaging;
using GameServer.Workers;
using Game = GameServer.Games.Game;
using Vector = global::Game.Vector;

public sealed class SnapshotCommandCodecRegistry
{
    private const string CommandField = "command";
    private const string RuleStepsField = "ruleSteps";
    private readonly FrozenDictionary<Type, ISnapshotCommandCodec> _codecsByType;
    private readonly FrozenDictionary<string, ISnapshotCommandCodec> _codecsByName;

    public SnapshotCommandCodecRegistry(IEnumerable<ISnapshotCommandCodec> codecs)
    {
        ArgumentNullException.ThrowIfNull(codecs);
        var registeredCodecs = codecs.ToArray();
        _codecsByType = registeredCodecs.ToFrozenDictionary(codec => codec.CommandType);
        _codecsByName = registeredCodecs.ToFrozenDictionary(codec => codec.Name, StringComparer.Ordinal);
    }

    public static SnapshotCommandCodecRegistry CreateDefault(
        IEnumerable<ISnapshotCommandCodec>? additionalCodecs = null,
        TimeProvider? timeProvider = null)
    {
        return new SnapshotCommandCodecRegistry(BuiltInCodecs(timeProvider ?? TimeProvider.System).Concat(additionalCodecs ?? []));
    }

    public string Encode(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var codec = _codecsByType.GetValueOrDefault(command.GetType())
            ?? throw new NotSupportedException($"Command '{command.GetType().Name}' cannot be included in a snapshot.");
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteString(CommandField, codec.Name);
        codec.WriteArguments(writer, command);
        writer.WriteEndObject();
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public ICommand Decode(string descriptor, Game game)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor);
        ArgumentNullException.ThrowIfNull(game);
        if (descriptor == nameof(EmptyCommand))
        {
            return new EmptyCommand();
        }

        using var document = JsonDocument.Parse(descriptor);
        var arguments = document.RootElement;
        var name = arguments.GetProperty(CommandField).GetString();
        return name is not null && _codecsByName.TryGetValue(name, out var codec)
            ? codec.ReadArguments(arguments, game)
            : throw new NotSupportedException($"Snapshot command '{name}' is not supported.");
    }

    private static ISnapshotCommandCodec[] BuiltInCodecs(TimeProvider timeProvider) =>
    [
        new SnapshotCommandCodec<EmptyCommand>(nameof(EmptyCommand), static (_, _) => { }, static (_, _) => new EmptyCommand()),
        new SnapshotCommandCodec<MoveGameItemCommand>(ServerCommandNames.Move,
            static (writer, command) => writer.WriteString("itemId", command.ItemId),
            static (arguments, game) => new MoveGameItemCommand(game.Scope, arguments.GetProperty("itemId").GetString()!)),
        new SnapshotCommandCodec<SuspendGameCommand>(ServerCommandNames.Suspend,
            static (writer, command) => writer.WriteBoolean("resumeRequested", command.ResumeRequested),
            (arguments, game) => RestoreSuspend(arguments, game, timeProvider)),
        new SnapshotCommandCodec<CreateGameItemMacroCommand>(ServerCommandNames.CreateItem, WriteCreateArguments, RestoreCreateItem)
    ];

    private static SuspendGameCommand RestoreSuspend(JsonElement arguments, Game game, TimeProvider timeProvider)
    {
        var command = new SuspendGameCommand(game, timeProvider);
        if (arguments.TryGetProperty("resumeRequested", out var resumeRequested) && resumeRequested.ValueKind == JsonValueKind.True)
        {
            command.TryRequestResume();
        }

        return command;
    }

    private static void WriteCreateArguments(Utf8JsonWriter writer, CreateGameItemMacroCommand command)
    {
        var specification = command.Specification;
        writer.WriteString("itemId", specification.ItemId);
        writer.WriteString("type", specification.DomainType);
        writer.WritePropertyName("position");
        JsonSerializer.Serialize(writer, specification.Position.Coordinates);
        writer.WritePropertyName("speed");
        JsonSerializer.Serialize(writer, specification.Speed.Coordinates);
        writer.WritePropertyName(RuleStepsField);
        JsonSerializer.Serialize(writer, command.RuleSteps);
    }

    private static CreateGameItemMacroCommand RestoreCreateItem(JsonElement arguments, Game game)
    {
        var specification = new GameItemCreationSpecification(
            arguments.GetProperty("itemId").GetString()!,
            arguments.GetProperty("type").GetString()!,
            ReadVector(arguments, "position"),
            ReadVector(arguments, "speed"));
        var pipeline = new CreateGameItemPipeline(game.Scope, specification);
        return arguments.TryGetProperty(RuleStepsField, out var ruleSteps)
            ? pipeline.Build(ruleSteps.EnumerateArray().Select(step => step.GetString()
                ?? throw new JsonException("Rule steps must be strings.")))
            : pipeline.Build();
    }

    private static Vector ReadVector(JsonElement arguments, string name) =>
        new(arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(coordinate => coordinate.GetInt32()).ToArray()
            : [0, 0]);
}
