using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed record RuleRange(int Minimum, int Maximum)
{
    public string? Normalize(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
            && number >= Minimum && number <= Maximum ? number.ToString(CultureInfo.InvariantCulture) : null;
}

public sealed record RuleSetting(GameRuleDefinition Initial, Func<string, string?> Normalize,
    RuleRange? Range = null, string? Suggested = null)
{
    public static RuleSetting Number(GameRuleDefinition initial, RuleRange range, string? suggested = null) =>
        new(initial, range.Normalize, range, suggested);
}

public sealed record RulePreset(string Name, IReadOnlyDictionary<string, string> Changes);

public sealed class RuleBook
{
    private readonly FrozenDictionary<string, RuleSetting> _settings;
    public ImmutableArray<GameRuleSet> Presets { get; }
    public ImmutableArray<GameRuleDefinition> Suggestions { get; }
    public string Version { get; }

    public RuleBook(string version, IEnumerable<RuleSetting> definitions, IEnumerable<RulePreset> presets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        Version = version;
        var settings = definitions.ToImmutableArray();
        _settings = settings.ToImmutableDictionary(item => item.Initial.RuleId, StringComparer.OrdinalIgnoreCase)
            .ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        var defaults = settings.Select(item => Require(item.Initial)).ToImmutableArray();
        Suggestions = settings.Where(item => item.Suggested is not null)
            .Select(item => Require(item.Initial with { Value = item.Suggested! })).ToImmutableArray();
        Presets = presets.Select(preset => new GameRuleSet(new(preset.Name),
            Apply(defaults, preset.Changes.Select(change => new GameRuleDefinition(change.Key, "", change.Value))))
            { Version = version }).ToImmutableArray();
        if (Presets.IsEmpty || defaults.IsEmpty)
        {
            throw new ArgumentException("At least one preset and setting are required.");
        }
    }

    public RuleRange? Range(string id) => _settings[id].Range;

    public Option<GameRuleDefinition> Validate(GameRuleDefinition candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate.RuleId) || !_settings.TryGetValue(candidate.RuleId, out var setting))
        {
            return Option<GameRuleDefinition>.None;
        }

        return setting.Normalize(candidate.Value) is { } normalized
            ? Option<GameRuleDefinition>.Some(setting.Initial with { Value = normalized })
            : Option<GameRuleDefinition>.None;
    }

    public PregameResult<ImmutableArray<GameRuleDefinition>> Normalize(IEnumerable<GameRuleDefinition> rules)
    {
        var selected = rules.Select(Validate).ToImmutableArray();
        var values = selected.Where(result => result.IsSome).Select(result => result.GetValueOrDefault(null!)).ToImmutableArray();
        return values.DistinctBy(rule => rule.RuleId).Count() == selected.Length
            ? PregameResult<ImmutableArray<GameRuleDefinition>>.Success(values)
            : PregameResult<ImmutableArray<GameRuleDefinition>>.Fail(PregameErrorCode.InvalidRule, "Invalid or duplicate setting.");
    }

    public ImmutableArray<GameRuleDefinition> Apply(ImmutableArray<GameRuleDefinition> rules,
        IEnumerable<GameRuleDefinition> changes)
    {
        var overrides = changes.Select(Require).ToImmutableDictionary(rule => rule.RuleId);
        return rules.Select(rule => overrides.GetValueOrDefault(rule.RuleId, rule)).ToImmutableArray();
    }

    private GameRuleDefinition Require(GameRuleDefinition rule) =>
        Validate(rule).Match(value => value, () => throw new ArgumentException($"Unsupported rule value: {rule.RuleId}."));
}
