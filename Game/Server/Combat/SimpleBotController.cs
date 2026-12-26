using System.Collections.Immutable;
using System.Text.Json;
using Game;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Messaging;

namespace GameServer.Combat;

public interface IBotController
{
    ImmutableArray<InboundMessage> ComputeCommands(IReadOnlyGameScope scope, PlayerId botPlayerId,
        string botShipId, MatchId matchId, int routingKey);
}

public sealed class SimpleBotController : IBotController
{
    private const int AimToleranceDegrees = 22;
    private const int RotationStepDegrees = 12;
    private const int MinimumPreferredDistance = 170;
    private const int MaximumPreferredDistance = 360;

    public ImmutableArray<InboundMessage> ComputeCommands(
        IReadOnlyGameScope scope,
        PlayerId botPlayerId,
        string botShipId,
        MatchId matchId,
        int routingKey)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(botShipId);

        if (!scope.Contains(botShipId))
        {
            return [];
        }

        IReadOnlyGameItem botShip = scope.GetItem(botShipId);
        if (CombatVectorMath.ReadIntProperty(botShip, CombatItemProperties.Health, 0) <= 0)
        {
            return [];
        }

        IReadOnlyGameItem? opponentShip = scope.ItemIds
            .Where(itemId => !string.Equals(itemId, botShipId, StringComparison.Ordinal))
            .Select(scope.GetItem)
            .FirstOrDefault(item =>
                string.Equals(CombatVectorMath.ReadStringProperty(item, GameItemProperty.DomainType, string.Empty), CombatItemProperties.ShipType, StringComparison.Ordinal)
                && CombatVectorMath.ReadIntProperty(item, CombatItemProperties.Health, 0) > 0);

        if (opponentShip is null)
        {
            return [];
        }

        Vector botPosition = CombatVectorMath.ReadVectorProperty(botShip, GameItemProperty.Position);
        Vector targetPosition = CombatVectorMath.ReadVectorProperty(opponentShip, GameItemProperty.Position);
        double deltaX = targetPosition.Coordinates[0] - botPosition.Coordinates[0];
        double deltaY = targetPosition.Coordinates[1] - botPosition.Coordinates[1];
        double distance = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        int desiredAngle = CombatVectorMath.NormalizeDegrees((int)Math.Round(Math.Atan2(deltaY, deltaX) * 180.0 / Math.PI));
        int currentAngle = CombatVectorMath.ReadIntProperty(botShip, CombatItemProperties.AngleDegrees, 0);
        int angleError = ComputeSignedAngleDelta(currentAngle, desiredAngle);
        int currentThrust = CombatVectorMath.ReadIntProperty(botShip, CombatItemProperties.Thrust, 0);
        int cooldownTicks = CombatVectorMath.ReadIntProperty(botShip, CombatItemProperties.CooldownTicks, 0);

        IEnumerable<InboundMessage> rotationMessages = Math.Abs(angleError) > 6
            ? [CreateCommandMessage(
                matchId,
                routingKey,
                botPlayerId,
                CombatCommandNames.Rotate,
                JsonSerializer.Serialize(new { itemId = botShipId, deltaDegrees = Math.Clamp(angleError, -RotationStepDegrees, RotationStepDegrees) }))]
            : [];

        IEnumerable<InboundMessage> thrustMessages = ComputeThrustMessage(
            matchId,
            routingKey,
            botPlayerId,
            botShipId,
            distance,
            currentThrust);

        IEnumerable<InboundMessage> fireMessages = Math.Abs(angleError) <= AimToleranceDegrees && cooldownTicks == 0
            ? [CreateCommandMessage(
                matchId,
                routingKey,
                botPlayerId,
                CombatCommandNames.Fire,
                JsonSerializer.Serialize(new { itemId = botShipId }))]
            : [];

        return [.. rotationMessages, .. thrustMessages, .. fireMessages];
    }

    private static IEnumerable<InboundMessage> ComputeThrustMessage(
        MatchId matchId,
        int routingKey,
        PlayerId botPlayerId,
        string botShipId,
        double distance,
        int currentThrust)
    {
        if (distance > MaximumPreferredDistance && currentThrust < 10)
        {
            return [CreateCommandMessage(
                matchId,
                routingKey,
                botPlayerId,
                CombatCommandNames.Accelerate,
                JsonSerializer.Serialize(new { itemId = botShipId, delta = 2 }))];
        }

        if (distance < MinimumPreferredDistance && currentThrust > 2)
        {
            return [CreateCommandMessage(
                matchId,
                routingKey,
                botPlayerId,
                CombatCommandNames.Brake,
                JsonSerializer.Serialize(new { itemId = botShipId, delta = 2 }))];
        }

        return [];
    }

    private static int ComputeSignedAngleDelta(int currentAngle, int desiredAngle)
    {
        int rawDelta = (desiredAngle - currentAngle + 540) % 360 - 180;
        return rawDelta;
    }

    private static InboundMessage CreateCommandMessage(
        MatchId matchId,
        int routingKey,
        PlayerId botPlayerId,
        string commandName,
        string argumentsJson) =>
        new(routingKey, matchId.ToString(), string.Empty, commandName, argumentsJson)
        {
            AuthenticatedPlayerId = botPlayerId.Value
        };
}
