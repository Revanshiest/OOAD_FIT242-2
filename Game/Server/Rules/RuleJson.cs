using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public static class RuleJson
{
    private sealed record Document(string Version, Dictionary<string, JsonElement> Presets);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public static RuleBook Load(string json, IEnumerable<RuleSetting> definitions)
    {
        try
        {
            var document = JsonSerializer.Deserialize<Document>(json, Options)
                ?? throw new InvalidDataException("Rule configuration is missing.");
            return new RuleBook(document.Version, definitions, document.Presets.Select(ReadPreset));
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Invalid preset or rule value.", exception);
        }
    }

    private static RulePreset ReadPreset(KeyValuePair<string, JsonElement> preset)
    {
        if (string.IsNullOrWhiteSpace(preset.Key) || preset.Key.Trim() != preset.Key)
        {
            throw new InvalidDataException("Invalid preset identifier.");
        }

        return new(preset.Key, ReadChanges(preset.Value)
            .ToImmutableDictionary(rule => rule.RuleId, rule => rule.Value, StringComparer.OrdinalIgnoreCase));
    }

    public static IEnumerable<GameRuleDefinition> ReadChanges(JsonElement changes)
    {
        if (changes.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Rules must be an object.");
        }

        return changes.EnumerateObject().Select(property => new GameRuleDefinition(
            property.Name, "", property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString()! : property.Value.GetRawText()));
    }
}
