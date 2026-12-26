using GameServer.Games.Pipeline;
using System.Text.Json;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Pregame;
using GameServer.Workers;
using GameInstance = GameServer.Games.Game;

namespace GameServer.Pregame;

public static class CombatCommandRegistrar
{
    private const string ItemIdArgumentName = "itemId";
    private const string DeltaDegreesArgumentName = "deltaDegrees";
    private const string DirectionArgumentName = "direction";
    private const string DeltaArgumentName = "delta";
    private const string PlayerIdArgumentName = "playerId";
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static void Register(
        JsonServerCommandDeserializer deserializer,
        MatchmakingConfiguration configuration,
        Action<MatchCompletionEvent> onMatchCompleted, MatchInitialization? initialization = null, CombatPlan? plan = null)
    {
        ArgumentNullException.ThrowIfNull(deserializer);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(onMatchCompleted);

        deserializer.RegisterPlayerAction(
            CombatCommandNames.Rotate, new OwnedItemAccess(),
            (arguments, targetGame) => BuildRotateCommand(arguments, targetGame, configuration),
            ItemIdArgumentName, DeltaDegreesArgumentName, DirectionArgumentName);
        deserializer.RegisterPlayerAction(
            CombatCommandNames.Accelerate, new OwnedItemAccess(),
            (arguments, targetGame) => BuildAccelerateCommand(arguments, targetGame, configuration),
            ItemIdArgumentName, DeltaArgumentName);
        deserializer.RegisterPlayerAction(
            CombatCommandNames.Brake, new OwnedItemAccess(),
            (arguments, targetGame) => BuildBrakeCommand(arguments, targetGame, configuration),
            ItemIdArgumentName, DeltaArgumentName);
        deserializer.RegisterPlayerAction(
            CombatCommandNames.Stop, new OwnedItemAccess(),
            (arguments, targetGame) => new StopShipCommand(targetGame.Scope, ReadRequiredItemId(arguments)),
            ItemIdArgumentName);
        deserializer.RegisterPlayerAction(
            CombatCommandNames.Fire, new OwnedItemAccess(),
            (arguments, targetGame) => new FireTorpedoCommand(targetGame.Scope, ReadRequiredItemId(arguments), configuration),
            ItemIdArgumentName);
        deserializer.RegisterServerAction(
            CombatCommandNames.ServerInitializeMatch,
            (arguments, targetGame) => BuildInitializeCommand(arguments, targetGame, initialization));
        deserializer.RegisterServerAction(
            CombatCommandNames.ServerAdvanceTick,
            (_, targetGame) => BuildTickCommand(targetGame, configuration, onMatchCompleted, plan));
        deserializer.RegisterServerAction(
            CombatCommandNames.ServerForfeitMatch,
            (arguments, targetGame) => BuildForfeitCommand(arguments, targetGame, onMatchCompleted, plan));
    }

    private static RotateShipCommand BuildRotateCommand(
        JsonElement arguments,
        GameInstance targetGame,
        MatchmakingConfiguration configuration)
    {
        string itemId = ReadRequiredItemId(arguments);
        int deltaDegrees = arguments.TryGetProperty(DeltaDegreesArgumentName, out JsonElement deltaElement)
            && deltaElement.ValueKind == JsonValueKind.Number
                ? deltaElement.GetInt32()
                : arguments.TryGetProperty(DirectionArgumentName, out JsonElement directionElement)
                    && directionElement.ValueKind == JsonValueKind.Number
                        ? directionElement.GetInt32() * configuration.ShipTurnRateDegrees
                        : configuration.ShipTurnRateDegrees;
        return new RotateShipCommand(targetGame.Scope, itemId, deltaDegrees);
    }

    private static AdjustShipThrustCommand BuildAccelerateCommand(
        JsonElement arguments,
        GameInstance targetGame,
        MatchmakingConfiguration configuration)
    {
        string itemId = ReadRequiredItemId(arguments);
        int delta = Math.Clamp(
            ReadOptionalInt(arguments, DeltaArgumentName, configuration.ShipAccelerationStep),
            1,
            CombatVectorMath.MaximumAccelerationDelta);
        return new AdjustShipThrustCommand(targetGame.Scope, itemId, delta, configuration.ShipMaxSpeed);
    }

    private static AdjustShipThrustCommand BuildBrakeCommand(
        JsonElement arguments,
        GameInstance targetGame,
        MatchmakingConfiguration configuration)
    {
        string itemId = ReadRequiredItemId(arguments);
        int delta = Math.Clamp(
            ReadOptionalInt(arguments, DeltaArgumentName, configuration.ShipAccelerationStep),
            1,
            CombatVectorMath.MaximumAccelerationDelta);
        return new AdjustShipThrustCommand(targetGame.Scope, itemId, -delta, configuration.ShipMaxSpeed);
    }

    private static ICommand BuildInitializeCommand(JsonElement arguments, GameInstance targetGame, MatchInitialization? initialization)
    {
        MatchInitializationPayload payload = JsonSerializer.Deserialize<MatchInitializationPayload>(
            arguments.GetRawText(),
            SerializerOptions)
            ?? throw new ArgumentException("Match initialization payload must not be null.");
        var command = new InitializeMatchCommand(targetGame.Scope, payload);
        return initialization?.Confirm(payload.MatchId, command) ?? command;
    }

    private static AdvanceMatchTickCommand BuildTickCommand(
        GameInstance targetGame,
        MatchmakingConfiguration configuration,
        Action<MatchCompletionEvent> onMatchCompleted, CombatPlan? plan)
    {
        MatchId matchId = Guid.TryParse(targetGame.GameId, out Guid parsedGuid)
            ? new MatchId(parsedGuid)
            : MatchId.New();
        return new AdvanceMatchTickCommand(
            targetGame.Scope,
            matchId,
            configuration.PickupSpawnIntervalTicks,
            configuration.PickupHealAmount,
            onMatchCompleted, plan);
    }

    private static ForfeitMatchCommand BuildForfeitCommand(
        JsonElement arguments,
        GameInstance targetGame,
        Action<MatchCompletionEvent> onMatchCompleted, CombatPlan? plan)
    {
        MatchId matchId = Guid.TryParse(targetGame.GameId, out Guid parsedGuid)
            ? new MatchId(parsedGuid)
            : MatchId.New();
        string playerId = arguments.TryGetProperty(PlayerIdArgumentName, out JsonElement playerElement)
            && playerElement.ValueKind == JsonValueKind.String
                ? playerElement.GetString() ?? string.Empty
                : throw new ArgumentException("Forfeit command requires 'playerId'.");
        return new ForfeitMatchCommand(targetGame.Scope, matchId, playerId, onMatchCompleted, plan);
    }

    private static string ReadRequiredItemId(JsonElement arguments) =>
        arguments.TryGetProperty(ItemIdArgumentName, out JsonElement itemIdElement)
            && itemIdElement.ValueKind == JsonValueKind.String
                ? itemIdElement.GetString() ?? throw new ArgumentException("Argument 'itemId' must not be empty.")
                : throw new ArgumentException("Argument 'itemId' is required.");

    private static int ReadOptionalInt(JsonElement arguments, string propertyName, int fallbackValue) =>
        arguments.TryGetProperty(propertyName, out JsonElement element)
            && element.ValueKind == JsonValueKind.Number
                ? element.GetInt32()
                : fallbackValue;
}
