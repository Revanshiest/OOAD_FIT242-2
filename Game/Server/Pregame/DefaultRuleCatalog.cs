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
    private readonly ConcurrentDictionary<PlayerRuleKey, RuleSelectionReadModel> _readModelsByPlayerAndRuleSet = new();
    private readonly ConcurrentDictionary<GameRuleSetId, ImmutableArray<GameRuleDefinition>> _approvedRulesByRuleSet = new();

    public DefaultRuleCatalog(AuthDomainEventBus eventBus, TimeProvider timeProvider)
    {
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _presets = BuildDefaultPresets();
        _presetsById = _presets.ToImmutableDictionary(ruleSet => ruleSet.RuleSetId);
        _availableOptionalRules = BuildAvailableOptionalRules();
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

                PlayerRuleKey key = new(command.Player.PlayerId, command.RuleSetId);
                ImmutableArray<GameRuleDefinition> existingApproved = _readModelsByPlayerAndRuleSet.TryGetValue(
                    key,
                    out RuleSelectionReadModel? existingModel)
                    ? existingModel.ApprovedRules
                    : [];
                RuleSelectionReadModel readModel = CreateReadModel(command.Player, command.RuleSetId, preset, existingApproved);
                _readModelsByPlayerAndRuleSet[key] = readModel;
                return PregameResult<RuleSelectionReadModel>.Success(readModel);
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

        _ = _approvedRulesByRuleSet.AddOrUpdate(
            command.RuleSetId,
            _ => [command.Rule],
            (_, existingRules) => MergeRule(existingRules, command.Rule));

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

        if (string.IsNullOrWhiteSpace(command.Rule.RuleId) || string.IsNullOrWhiteSpace(command.Rule.Name))
        {
            return PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.InvalidRule,
                "Rule identifier and name must not be empty.");
        }

        return TryGetPreset(command.RuleSetId).Match(
            preset =>
            {
                _ = BeginApproval(command);
                _ = IncludeRule(new AddRuleToGameRuleListCommand(command.RuleSetId, command.Rule));

                PlayerRuleKey key = new(command.Player.PlayerId, command.RuleSetId);
                RuleSelectionReadModel previousModel = _readModelsByPlayerAndRuleSet.TryGetValue(
                    key,
                    out RuleSelectionReadModel? existingModel)
                    ? existingModel
                    : CreateReadModel(command.Player, command.RuleSetId, preset, []);
                ImmutableArray<GameRuleDefinition> updatedApproved = MergeRule(previousModel.ApprovedRules, command.Rule);
                RuleSelectionReadModel updatedModel = previousModel with
                {
                    ApprovedRules = updatedApproved,
                    UpdatedAtUtc = _timeProvider.GetUtcNow()
                };
                _readModelsByPlayerAndRuleSet[key] = updatedModel;
                return PregameResult<RuleSelectionReadModel>.Success(updatedModel);
            },
            () => PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{command.RuleSetId}' was not found."));
    }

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
                PlayerRuleKey key = new(player.PlayerId, ruleSetId);
                RuleSelectionReadModel previousModel = _readModelsByPlayerAndRuleSet.TryGetValue(
                    key,
                    out RuleSelectionReadModel? existingModel)
                    ? existingModel
                    : CreateReadModel(player, ruleSetId, preset, []);
                ImmutableArray<GameRuleDefinition> updatedApproved = RemoveRuleById(previousModel.ApprovedRules, ruleId);
                RuleSelectionReadModel updatedModel = previousModel with
                {
                    ApprovedRules = updatedApproved,
                    UpdatedAtUtc = _timeProvider.GetUtcNow()
                };
                _readModelsByPlayerAndRuleSet[key] = updatedModel;
                return PregameResult<RuleSelectionReadModel>.Success(updatedModel);
            },
            () => PregameResult<RuleSelectionReadModel>.Fail(
                PregameErrorCode.RuleSetNotFound,
                $"Rule set '{ruleSetId}' was not found."));
    }

    public Option<RuleSelectionReadModel> GetReadModel(AuthenticatedPlayerContext player, GameRuleSetId ruleSetId)
    {
        ArgumentNullException.ThrowIfNull(player);

        PlayerRuleKey key = new(player.PlayerId, ruleSetId);
        if (_readModelsByPlayerAndRuleSet.TryGetValue(key, out RuleSelectionReadModel? storedModel))
        {
            return Option<RuleSelectionReadModel>.Some(storedModel);
        }

        return TryGetPreset(ruleSetId).Match(
            preset => Option<RuleSelectionReadModel>.Some(CreateReadModel(player, ruleSetId, preset, [])),
            () => Option<RuleSelectionReadModel>.None);
    }

    public Option<GameRuleDefinition> FindOptionalRuleById(string ruleId)
    {
        GameRuleDefinition? matchedRule = _availableOptionalRules.FirstOrDefault(
            rule => string.Equals(rule.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));
        return matchedRule is null
            ? Option<GameRuleDefinition>.None
            : Option<GameRuleDefinition>.Some(matchedRule);
    }

    public GameRuleSet BuildEffectiveRuleSet(GameRuleSetId ruleSetId)
    {
        ImmutableArray<GameRuleDefinition> approvedRules = _approvedRulesByRuleSet.GetValueOrDefault(ruleSetId, []);
        return BuildEffectiveRuleSet(ruleSetId, approvedRules);
    }

    public GameRuleSet BuildEffectiveRuleSet(
        GameRuleSetId ruleSetId,
        ImmutableArray<GameRuleDefinition> approvedRules)
    {
        GameRuleSet baseRuleSet = TryGetPreset(ruleSetId).GetValueOrDefault(_presets[0]);
        ImmutableArray<GameRuleDefinition> normalizedApproved = approvedRules.IsDefault ? [] : approvedRules;
        ImmutableArray<GameRuleDefinition> mergedRules = normalizedApproved.Aggregate(
            baseRuleSet.Rules,
            MergeRule);
        return new GameRuleSet(baseRuleSet.RuleSetId, mergedRules);
    }

    public GameRuleSet BuildRuleSetForPlayer(GameRuleSetId ruleSetId, PlayerId playerId)
    {
        PlayerRuleKey key = new(playerId, ruleSetId);
        ImmutableArray<GameRuleDefinition> approvedRules = _readModelsByPlayerAndRuleSet.TryGetValue(
            key,
            out RuleSelectionReadModel? storedModel)
            ? storedModel.ApprovedRules
            : [];
        return BuildEffectiveRuleSet(ruleSetId, approvedRules);
    }

    public RuleSelectionReadModel CreateReadModelForLobby(
        AuthenticatedPlayerContext player,
        GameRuleSetId ruleSetId,
        ImmutableArray<GameRuleDefinition> lobbyApprovedRules,
        DateTimeOffset updatedAtUtc)
    {
        GameRuleSet preset = TryGetPreset(ruleSetId).GetValueOrDefault(_presets[0]);
        ImmutableArray<GameRuleDefinition> normalizedApproved = lobbyApprovedRules.IsDefault ? [] : lobbyApprovedRules;
        return new RuleSelectionReadModel(
            player.PlayerId,
            player.SessionId,
            ruleSetId,
            [.. preset.Rules, .. _availableOptionalRules],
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
            [.. preset.Rules, .. _availableOptionalRules],
            approvedRules,
            _timeProvider.GetUtcNow());

    private static ImmutableArray<GameRuleDefinition> MergeRule(
        ImmutableArray<GameRuleDefinition> existingRules,
        GameRuleDefinition newRule) =>
        [.. existingRules.Where(rule => !string.Equals(rule.RuleId, newRule.RuleId, StringComparison.OrdinalIgnoreCase)), newRule];

    private static ImmutableArray<GameRuleSet> BuildDefaultPresets() =>
    [
        new GameRuleSet(
            new GameRuleSetId(ClassicDuelId),
            [
                new GameRuleDefinition(ArenaWidthRuleId, "Arena Width", "1200"),
                new GameRuleDefinition(ArenaHeightRuleId, "Arena Height", "800"),
                new GameRuleDefinition(ShipHealthRuleId, "Ship Health", "100"),
                new GameRuleDefinition(MeteoriteCountRuleId, "Meteorites", "4"),
                new GameRuleDefinition(MaxTicksRuleId, "Max Ticks", "1800"),
                new GameRuleDefinition(ProjectileDamageRuleId, "Torpedo Damage", "20"),
                new GameRuleDefinition(FireCooldownRuleId, "Reload Ticks", "5"),
                new GameRuleDefinition(ShipMaxSpeedRuleId, "Max Speed", "16"),
                new GameRuleDefinition(BotFallbackRuleId, "Bot Fallback", "true")
            ]),
        new GameRuleSet(
            new GameRuleSetId(RapidSkirmishId),
            [
                new GameRuleDefinition(ArenaWidthRuleId, "Arena Width", "1000"),
                new GameRuleDefinition(ArenaHeightRuleId, "Arena Height", "680"),
                new GameRuleDefinition(ShipHealthRuleId, "Ship Health", "60"),
                new GameRuleDefinition(MeteoriteCountRuleId, "Meteorites", "2"),
                new GameRuleDefinition(MaxTicksRuleId, "Max Ticks", "1200"),
                new GameRuleDefinition(ProjectileDamageRuleId, "Torpedo Damage", "25"),
                new GameRuleDefinition(FireCooldownRuleId, "Reload Ticks", "3"),
                new GameRuleDefinition(ShipMaxSpeedRuleId, "Max Speed", "20"),
                new GameRuleDefinition(BotFallbackRuleId, "Bot Fallback", "true")
            ]),
        new GameRuleSet(
            new GameRuleSetId(AsteroidGauntletId),
            [
                new GameRuleDefinition(ArenaWidthRuleId, "Arena Width", "1400"),
                new GameRuleDefinition(ArenaHeightRuleId, "Arena Height", "900"),
                new GameRuleDefinition(ShipHealthRuleId, "Ship Health", "120"),
                new GameRuleDefinition(MeteoriteCountRuleId, "Meteorites", "8"),
                new GameRuleDefinition(MaxTicksRuleId, "Max Ticks", "2400"),
                new GameRuleDefinition(ProjectileDamageRuleId, "Torpedo Damage", "20"),
                new GameRuleDefinition(FireCooldownRuleId, "Reload Ticks", "5"),
                new GameRuleDefinition(ShipMaxSpeedRuleId, "Max Speed", "15"),
                new GameRuleDefinition(BotFallbackRuleId, "Bot Fallback", "true")
            ])
    ];

    private static ImmutableArray<GameRuleDefinition> BuildAvailableOptionalRules() =>
    [
        new GameRuleDefinition(ProjectileDamageRuleId, "Heavy Torpedoes", "35"),
        new GameRuleDefinition(FireCooldownRuleId, "Rapid Reload", "2"),
        new GameRuleDefinition(MeteoriteCountRuleId, "Dense Asteroid Field", "10"),
        new GameRuleDefinition(ShipMaxSpeedRuleId, "Overdrive Thrusters", "22"),
        new GameRuleDefinition(ShipHealthRuleId, "Reinforced Hull", "160"),
        new GameRuleDefinition(BotFallbackRuleId, "Bot Fallback Enabled", "true")
    ];

    private readonly record struct PlayerRuleKey(PlayerId PlayerId, GameRuleSetId RuleSetId);
}
