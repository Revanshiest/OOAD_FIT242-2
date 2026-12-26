using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;

namespace GameServer.Pregame;

public sealed class DefaultRuleCatalog : IRuleApprovalPort, IPregameRuleSelectionReadModelQuery
{
    public const string ClassicDuelId = "classic-duel";
    public const string RapidSkirmishId = "rapid-skirmish";
    public const string AsteroidGauntletId = "asteroid-gauntlet";

    public const string ArenaWidthRuleId = "arena-width";
    public const string ArenaHeightRuleId = "arena-height";
    public const string ShipHealthRuleId = "ship-health";
    public const string MeteoriteCountRuleId = "meteorite-count";
    public const string MaxTicksRuleId = "max-ticks";
    public const string ProjectileDamageRuleId = "projectile-damage";
    public const string FireCooldownRuleId = "fire-cooldown";
    public const string ShipMaxSpeedRuleId = "ship-max-speed";
    public const string BotFallbackRuleId = "bot-fallback";

    private readonly AuthDomainEventBus _eventBus;
    private readonly TimeProvider _timeProvider;
    private readonly ImmutableDictionary<GameRuleSetId, GameRuleSet> _presetsById;
    private readonly ImmutableArray<GameRuleSet> _presets;
    private readonly ImmutableArray<GameRuleDefinition> _availableOptionalRules;
    private readonly ConcurrentDictionary<PlayerRuleKey, ImmutableArray<GameRuleDefinition>> _changes = new();
    public RuleBook Book { get; }

    public DefaultRuleCatalog(AuthDomainEventBus eventBus, TimeProvider timeProvider, RuleBook? book = null)
    {
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        Book = book ?? DuelBalance.Create(MatchmakingConfiguration.CreateDefault());
        _presets = Book.Presets;
        _presetsById = _presets.ToImmutableDictionary(ruleSet => ruleSet.RuleSetId);
        _availableOptionalRules = Book.Suggestions;
    }

    public ImmutableArray<GameRuleSet> GetPresets() => _presets;

    public ImmutableArray<GameRuleDefinition> GetAvailableOptionalRules() => _availableOptionalRules;

    public Option<GameRuleSet> TryGetPreset(GameRuleSetId ruleSetId) =>
        _presetsById.TryGetValue(ruleSetId, out GameRuleSet? ruleSet)
            ? Option<GameRuleSet>.Some(ruleSet)
            : Option<GameRuleSet>.None;

    public RuleSelectionModeEnteredEvent StartSelectingRules(StartSelectingGameRulesCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        RuleSelectionModeEnteredEvent selectionEvent = new(
            command.Player.PlayerId,
            command.Player.SessionId,
            command.RuleSetId,
            _timeProvider.GetUtcNow());
        _eventBus.Publish(selectionEvent);
        return selectionEvent;
    }

    public RuleSelectionWindowOpenedEvent OpenSelectionWindow(OpenRuleSelectionWindowCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        RuleSelectionWindowOpenedEvent windowEvent = new(
            command.Player.PlayerId,
            command.Player.SessionId,
            command.RuleSetId,
            _timeProvider.GetUtcNow());
        _eventBus.Publish(windowEvent);
        return windowEvent;
    }

    public PregameResult<RuleSelectionReadModel> SelectRuleSet(StartSelectingGameRulesCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return TryGetPreset(command.RuleSetId).Match(
            preset =>
            {
                _ = StartSelectingRules(command);
                _ = OpenSelectionWindow(new OpenRuleSelectionWindowCommand(command.Player, command.RuleSetId));

                return PregameResult<RuleSelectionReadModel>.Success(
                    CreateReadModel(command.Player, command.RuleSetId, preset, Changes(command.Player.PlayerId, command.RuleSetId)));
            },
            () => PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{command.RuleSetId}' was not found."));
    }

    public RuleProcessingStartedEvent BeginApproval(ApproveRuleInRuleListCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        RuleProcessingStartedEvent processingEvent = new(
            command.Player.PlayerId,
            command.RuleSetId,
            command.Rule,
            _timeProvider.GetUtcNow());
        _eventBus.Publish(processingEvent);
        return processingEvent;
    }

    public SelectedRuleIncludedInGameRulesEvent IncludeRule(AddRuleToGameRuleListCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        SelectedRuleIncludedInGameRulesEvent includedEvent = new(
            command.RuleSetId,
            command.Rule,
            _timeProvider.GetUtcNow());
        _eventBus.Publish(includedEvent);
        return includedEvent;
    }

    public PregameResult<RuleSelectionReadModel> ApproveRuleForPlayer(ApproveRuleInRuleListCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return Book.Validate(command.Rule).Match(
            rule => Approve(command with { Rule = rule }),
            () => PregameResult<RuleSelectionReadModel>.Fail(PregameErrorCode.InvalidRule, "Unsupported rule or value."));
    }

    private PregameResult<RuleSelectionReadModel> Approve(ApproveRuleInRuleListCommand command)
    {
        return TryGetPreset(command.RuleSetId).Match(
            preset =>
            {
                _ = BeginApproval(command);
                _ = IncludeRule(new AddRuleToGameRuleListCommand(command.RuleSetId, command.Rule));

                var changes = _changes.AddOrUpdate(new(command.Player.PlayerId, command.RuleSetId),
                    [command.Rule], (_, current) => MergeRule(current, command.Rule));
                return PregameResult<RuleSelectionReadModel>.Success(
                    CreateReadModel(command.Player, command.RuleSetId, preset, changes));
            },
            () => PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{command.RuleSetId}' was not found."));
    }

    public PregameResult<RuleSelectionReadModel> ReplaceSelection(AuthenticatedPlayerContext player,
        GameRuleSetId id, IEnumerable<GameRuleDefinition> selection) =>
        TryGetPreset(id).Match(
            preset => Book.Normalize(selection).Map(changes =>
            {
                _changes[new(player.PlayerId, id)] = changes;
                return CreateReadModel(player, id, preset, changes);
            }),
            () => PregameResult<RuleSelectionReadModel>.Fail(PregameErrorCode.RuleSetNotFound, "Unknown preset."));

    public PregameResult<RuleSelectionReadModel> RemoveApprovedRuleForPlayer(
        AuthenticatedPlayerContext player,
        GameRuleSetId ruleSetId,
        string ruleId)
    {
        ArgumentNullException.ThrowIfNull(player);

        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.InvalidRule,
                "Rule identifier must not be empty.");
        }

        return TryGetPreset(ruleSetId).Match(
            preset =>
            {
                var changes = _changes.AddOrUpdate(new(player.PlayerId, ruleSetId),
                    [], (_, current) => RemoveRuleById(current, ruleId));
                return PregameResult<RuleSelectionReadModel>.Success(CreateReadModel(player, ruleSetId, preset, changes));
            },
            () => PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{ruleSetId}' was not found."));
    }

    public Option<RuleSelectionReadModel> GetReadModel(AuthenticatedPlayerContext player, GameRuleSetId ruleSetId)
    {
        ArgumentNullException.ThrowIfNull(player);

        return TryGetPreset(ruleSetId).Map(preset =>
            CreateReadModel(player, ruleSetId, preset, Changes(player.PlayerId, ruleSetId)));
    }

    private ImmutableArray<GameRuleDefinition> Changes(PlayerId playerId, GameRuleSetId id) =>
        _changes.GetValueOrDefault(new PlayerRuleKey(playerId, id), []);

    public Option<GameRuleDefinition> FindOptionalRuleById(string ruleId)
    {
        GameRuleDefinition? matchedRule = _availableOptionalRules.FirstOrDefault(
            rule => string.Equals(rule.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));
        return matchedRule is null
            ? Option<GameRuleDefinition>.None
            : Option<GameRuleDefinition>.Some(matchedRule);
    }

    public GameRuleSet BuildEffectiveRuleSet(GameRuleSetId ruleSetId) =>
        _presetsById.TryGetValue(ruleSetId, out var preset) ? preset
            : throw new ArgumentException("Unknown preset.", nameof(ruleSetId));

    public GameRuleSet BuildEffectiveRuleSet(GameRuleSetId ruleSetId, ImmutableArray<GameRuleDefinition> approvedRules)
    {
        var preset = BuildEffectiveRuleSet(ruleSetId);
        return preset with { Rules = Book.Apply(preset.Rules, approvedRules.IsDefault ? [] : approvedRules) };
    }

    public GameRuleSet BuildRuleSetForPlayer(GameRuleSetId ruleSetId, PlayerId playerId)
    {
        return BuildEffectiveRuleSet(ruleSetId, Changes(playerId, ruleSetId));
    }

    public RuleSelectionReadModel CreateReadModelForLobby(
        AuthenticatedPlayerContext player,
        GameRuleSetId ruleSetId,
        ImmutableArray<GameRuleDefinition> lobbyApprovedRules,
        DateTimeOffset updatedAtUtc)
    {
        GameRuleSet preset = BuildEffectiveRuleSet(ruleSetId);
        ImmutableArray<GameRuleDefinition> normalizedApproved = lobbyApprovedRules.IsDefault ? [] : lobbyApprovedRules;
        return new RuleSelectionReadModel(
            player.PlayerId,
            player.SessionId,
            ruleSetId,
            preset.Rules,
            normalizedApproved,
            updatedAtUtc);
    }

    public static ImmutableArray<GameRuleDefinition> MergeRuleDefinition(
        ImmutableArray<GameRuleDefinition> existingRules,
        GameRuleDefinition newRule) =>
        MergeRule(existingRules.IsDefault ? [] : existingRules, newRule);

    public static ImmutableArray<GameRuleDefinition> RemoveRuleById(
        ImmutableArray<GameRuleDefinition> existingRules,
        string ruleId) =>
        (existingRules.IsDefault ? [] : existingRules)
            .Where(rule => !string.Equals(rule.RuleId, ruleId, StringComparison.OrdinalIgnoreCase))
            .ToImmutableArray();

    public static int ReadIntRule(GameRuleSet ruleSet, string ruleId, int fallbackValue)
    {
        ArgumentNullException.ThrowIfNull(ruleSet);

        GameRuleDefinition? definition = ruleSet.Rules.FirstOrDefault(
            rule => string.Equals(rule.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));
        return definition is not null
            && int.TryParse(definition.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedValue)
            ? parsedValue
            : fallbackValue;
    }

    private RuleSelectionReadModel CreateReadModel(
        AuthenticatedPlayerContext player,
        GameRuleSetId ruleSetId,
        GameRuleSet preset,
        ImmutableArray<GameRuleDefinition> approvedRules) =>
        new(
            player.PlayerId,
            player.SessionId,
            ruleSetId,
            preset.Rules,
            approvedRules,
            _timeProvider.GetUtcNow());

    private static ImmutableArray<GameRuleDefinition> MergeRule(
        ImmutableArray<GameRuleDefinition> existingRules,
        GameRuleDefinition newRule) =>
        [.. existingRules.Where(rule => !string.Equals(rule.RuleId, newRule.RuleId, StringComparison.OrdinalIgnoreCase)), newRule];

    private readonly record struct PlayerRuleKey(PlayerId PlayerId, GameRuleSetId RuleSetId);
}
