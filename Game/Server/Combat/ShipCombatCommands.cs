using Game;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Pregame;

namespace GameServer.Combat;

public static class CombatVectorMath
{
    public const int FullCircleDegrees = 360;
    public const int DegreesPerEighth = 45;
    public const int MaximumTurnDeltaDegrees = 45;
    public const int MaximumAccelerationDelta = 6;

    public static int NormalizeDegrees(int rawDegrees)
    {
        int remainder = rawDegrees % FullCircleDegrees;
        return remainder < 0 ? remainder + FullCircleDegrees : remainder;
    }

    public static int DegreesToDirectionEighth(int angleDegrees) =>
        (NormalizeDegrees(angleDegrees) / DegreesPerEighth) % 8;

    public static Vector ComputeVelocity(int angleDegrees, int magnitude)
    {
        double radians = NormalizeDegrees(angleDegrees) * Math.PI / 180.0;
        int velocityX = (int)Math.Round(Math.Cos(radians) * magnitude);
        int velocityY = (int)Math.Round(Math.Sin(radians) * magnitude);
        return new Vector([velocityX, velocityY]);
    }

    public static int ComputeDistanceSquared(Vector firstPosition, Vector secondPosition)
    {
        long deltaX = (long)firstPosition.Coordinates[0] - secondPosition.Coordinates[0];
        long deltaY = (long)firstPosition.Coordinates[1] - secondPosition.Coordinates[1];
        long sumSquares = deltaX * deltaX + deltaY * deltaY;
        return sumSquares > int.MaxValue ? int.MaxValue : (int)sumSquares;
    }

    public static Vector ClampToArena(Vector position, int arenaWidth, int arenaHeight, int padding)
    {
        int clampedX = Math.Clamp(position.Coordinates[0], padding, Math.Max(padding, arenaWidth - padding));
        int clampedY = Math.Clamp(position.Coordinates[1], padding, Math.Max(padding, arenaHeight - padding));
        return new Vector([clampedX, clampedY]);
    }

    public static int ReadIntProperty(IReadOnlyGameItem item, string propertyName, int fallbackValue) =>
        item.PropertyNames.Contains(propertyName, StringComparer.Ordinal)
            && item.GetProperty(propertyName) is int integerValue
                ? integerValue
                : fallbackValue;

    public static string ReadStringProperty(IReadOnlyGameItem item, string propertyName, string fallbackValue) =>
        item.PropertyNames.Contains(propertyName, StringComparer.Ordinal)
            && item.GetProperty(propertyName) is string stringValue
                ? stringValue
                : fallbackValue;

    public static bool ReadBoolProperty(IReadOnlyGameItem item, string propertyName) =>
        item.PropertyNames.Contains(propertyName, StringComparer.Ordinal)
            && item.GetProperty(propertyName) is bool boolValue
            && boolValue;

    public static Vector ReadVectorProperty(IReadOnlyGameItem item, string propertyName) =>
        item.PropertyNames.Contains(propertyName, StringComparer.Ordinal)
            && item.GetProperty(propertyName) is Vector vectorValue
                ? vectorValue
                : new Vector([0, 0]);
}

public sealed class RotateShipCommand(IScope scope, string itemId, int deltaDegrees) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly string _itemId = string.IsNullOrWhiteSpace(itemId)
        ? throw new ArgumentException("Item identifier must not be empty.", nameof(itemId))
        : itemId;

    public void Execute()
    {
        IMutableGameItem ship = _scope.GetItem(_itemId).RequireMutable();
        if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 1) <= 0)
        {
            return;
        }

        int clampedDelta = Math.Clamp(
            deltaDegrees,
            -CombatVectorMath.MaximumTurnDeltaDegrees,
            CombatVectorMath.MaximumTurnDeltaDegrees);
        int currentAngle = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.AngleDegrees, 0);
        int updatedAngle = CombatVectorMath.NormalizeDegrees(currentAngle + clampedDelta);
        int currentThrust = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Thrust, 0);

        ship.SetProperty(CombatItemProperties.AngleDegrees, updatedAngle);
        ship.SetProperty(CombatItemProperties.Direction, CombatVectorMath.DegreesToDirectionEighth(updatedAngle));
        ship.SetProperty(GameItemProperty.Speed, CombatVectorMath.ComputeVelocity(updatedAngle, currentThrust));
    }
}

public sealed class AdjustShipThrustCommand(IScope scope, string itemId, int deltaThrust, int maxSpeed) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly string _itemId = string.IsNullOrWhiteSpace(itemId)
        ? throw new ArgumentException("Item identifier must not be empty.", nameof(itemId))
        : itemId;
    private readonly int _maxSpeed = Math.Max(1, maxSpeed);

    public void Execute()
    {
        IMutableGameItem ship = _scope.GetItem(_itemId).RequireMutable();
        if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 1) <= 0)
        {
            return;
        }

        int currentThrust = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Thrust, 0);
        int effectiveMaxSpeed = _scope.Contains(CombatItemProperties.MatchMetaItemId)
            ? CombatVectorMath.ReadIntProperty(
                _scope.GetItem(CombatItemProperties.MatchMetaItemId),
                CombatItemProperties.ShipMaxSpeedConfig,
                _maxSpeed)
            : _maxSpeed;
        int updatedThrust = Math.Clamp(currentThrust + deltaThrust, 0, Math.Max(1, effectiveMaxSpeed));
        int currentAngle = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.AngleDegrees, 0);

        ship.SetProperty(CombatItemProperties.Thrust, updatedThrust);
        ship.SetProperty(GameItemProperty.Speed, CombatVectorMath.ComputeVelocity(currentAngle, updatedThrust));
    }
}

public sealed class StopShipCommand(IScope scope, string itemId) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly string _itemId = string.IsNullOrWhiteSpace(itemId)
        ? throw new ArgumentException("Item identifier must not be empty.", nameof(itemId))
        : itemId;

    public void Execute()
    {
        IMutableGameItem ship = _scope.GetItem(_itemId).RequireMutable();
        ship.SetProperty(CombatItemProperties.Thrust, 0);
        ship.SetProperty(GameItemProperty.Speed, new Vector([0, 0]));
    }
}

public sealed class FireTorpedoCommand(IScope scope, string itemId, MatchmakingConfiguration defaultConfiguration) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly string _itemId = string.IsNullOrWhiteSpace(itemId)
        ? throw new ArgumentException("Item identifier must not be empty.", nameof(itemId))
        : itemId;
    private readonly MatchmakingConfiguration _defaultConfiguration =
        defaultConfiguration ?? throw new ArgumentNullException(nameof(defaultConfiguration));

    public void Execute()
    {
        IMutableGameItem ship = _scope.GetItem(_itemId).RequireMutable();
        int health = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 1);
        int cooldown = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.CooldownTicks, 0);
        if (health <= 0 || cooldown > 0)
        {
            return;
        }

        string ownerPlayerId = CombatVectorMath.ReadStringProperty(ship, GameItemProperty.Owner, string.Empty);
        Vector shipPosition = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position);
        int shipAngle = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.AngleDegrees, 0);
        int shipRadius = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, _defaultConfiguration.ShipCollisionRadius);

        (int projectileSpeed, int projectileDamage, int projectileLifetime, int fireCooldown, int sequence) = ReadCombatSettings();
        Vector offsetVector = CombatVectorMath.ComputeVelocity(shipAngle, shipRadius + _defaultConfiguration.ProjectileCollisionRadius + 4);
        Vector spawnPosition = shipPosition + offsetVector;
        Vector velocityVector = CombatVectorMath.ComputeVelocity(shipAngle, projectileSpeed);
        string torpedoId = $"torpedo-{sequence}";

        GameItemCreationSpecification specification = new(
            torpedoId,
            CombatItemProperties.TorpedoType,
            spawnPosition,
            velocityVector,
            string.IsNullOrWhiteSpace(ownerPlayerId) ? null : ownerPlayerId);
        new CreateGameItemPipeline(_scope, specification).Build().Execute();

        IMutableGameItem torpedo = _scope.GetItem(torpedoId).RequireMutable();
        torpedo.SetProperty(CombatItemProperties.AngleDegrees, shipAngle);
        torpedo.SetProperty(CombatItemProperties.Direction, CombatVectorMath.DegreesToDirectionEighth(shipAngle));
        torpedo.SetProperty(CombatItemProperties.Radius, _defaultConfiguration.ProjectileCollisionRadius);
        torpedo.SetProperty(CombatItemProperties.Damage, projectileDamage);
        torpedo.SetProperty(CombatItemProperties.RemainingLifetimeTicks, projectileLifetime);

        ship.SetProperty(CombatItemProperties.CooldownTicks, fireCooldown);
        ship.SetProperty(CombatItemProperties.FiringFlashTicks, 3);
    }

    private (int Speed, int Damage, int Lifetime, int Cooldown, int Sequence) ReadCombatSettings()
    {
        if (!_scope.Contains(CombatItemProperties.MatchMetaItemId))
        {
            return (
                _defaultConfiguration.ProjectileSpeed,
                _defaultConfiguration.ProjectileDamage,
                _defaultConfiguration.ProjectileLifetimeTicks,
                _defaultConfiguration.FireCooldownTicks,
                Math.Abs(Environment.TickCount));
        }

        IMutableGameItem meta = _scope.GetItem(CombatItemProperties.MatchMetaItemId).RequireMutable();
        int sequence = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.NextProjectileSequence, 1);
        meta.SetProperty(CombatItemProperties.NextProjectileSequence, sequence + 1);

        return (
            CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ProjectileSpeedConfig, _defaultConfiguration.ProjectileSpeed),
            CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ProjectileDamageConfig, _defaultConfiguration.ProjectileDamage),
            CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ProjectileLifetimeConfig, _defaultConfiguration.ProjectileLifetimeTicks),
            CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.FireCooldownConfig, _defaultConfiguration.FireCooldownTicks),
            sequence);
    }
}
