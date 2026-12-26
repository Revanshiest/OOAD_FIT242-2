using System.Collections.Immutable;
using Game;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Games.Pipeline;

namespace GameServer.Combat;

public sealed class InitializeMatchCommand(IScope scope, MatchInitializationPayload payload) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly MatchInitializationPayload _payload = payload ?? throw new ArgumentNullException(nameof(payload));

    public void Execute()
    {
        if (_scope.Contains(CombatItemProperties.MatchMetaItemId))
        {
            return;
        }

        RegisterMatchMeta();
        _ = _payload.Ships.Aggregate(0, (count, shipSpec) =>
        {
            SpawnShip(shipSpec);
            return count + 1;
        });
        _ = _payload.Meteorites.Aggregate(0, (count, meteoriteSpec) =>
        {
            SpawnMeteorite(meteoriteSpec);
            return count + 1;
        });
    }

    private void RegisterMatchMeta()
    {
        GameItem meta = new();
        meta.SetProperty(GameItemProperty.DomainType, CombatItemProperties.MatchMetaType);
        meta.SetProperty(CombatItemProperties.MatchStatus, "Active");
        meta.SetProperty(CombatItemProperties.MatchTick, 0);
        meta.SetProperty(CombatItemProperties.MaxTicks, _payload.Parameters.MaxTicks);
        meta.SetProperty(CombatItemProperties.ArenaWidth, _payload.Parameters.ArenaWidth);
        meta.SetProperty(CombatItemProperties.ArenaHeight, _payload.Parameters.ArenaHeight);
        meta.SetProperty(CombatItemProperties.WinnerPlayerId, string.Empty);
        meta.SetProperty(CombatItemProperties.CompletionReason, string.Empty);
        meta.SetProperty(
            CombatItemProperties.ParticipantIds,
            string.Join(",", _payload.Ships.Select(ship => ship.OwnerPlayerId)));
        meta.SetProperty(CombatItemProperties.NextProjectileSequence, 1);
        meta.SetProperty(CombatItemProperties.ProjectileDamageConfig, _payload.Parameters.ProjectileDamage);
        meta.SetProperty(CombatItemProperties.ProjectileSpeedConfig, _payload.Parameters.ProjectileSpeed);
        meta.SetProperty(CombatItemProperties.ProjectileLifetimeConfig, _payload.Parameters.ProjectileLifetimeTicks);
        meta.SetProperty(CombatItemProperties.FireCooldownConfig, _payload.Parameters.FireCooldownTicks);
        meta.SetProperty(CombatItemProperties.ShipMaxSpeedConfig, _payload.Parameters.ShipMaxSpeed);
        _scope.Register(CombatItemProperties.MatchMetaItemId, meta);
    }

    private void SpawnShip(ShipSpawnSpec shipSpec)
    {
        GameItemCreationSpecification specification = new(
            shipSpec.ShipId,
            CombatItemProperties.ShipType,
            new Vector([shipSpec.PositionX, shipSpec.PositionY]),
            new Vector([0, 0]),
            shipSpec.OwnerPlayerId);
        new CreateGameItemPipeline(_scope, specification).Build().Execute();

        IMutableGameItem ship = _scope.GetItem(shipSpec.ShipId).RequireMutable();
        ship.SetProperty(CombatItemProperties.AngleDegrees, CombatVectorMath.NormalizeDegrees(shipSpec.AngleDegrees));
        ship.SetProperty(CombatItemProperties.Direction, CombatVectorMath.DegreesToDirectionEighth(shipSpec.AngleDegrees));
        ship.SetProperty(CombatItemProperties.Thrust, 0);
        ship.SetProperty(CombatItemProperties.Health, shipSpec.MaxHealth);
        ship.SetProperty(CombatItemProperties.MaxHealth, shipSpec.MaxHealth);
        ship.SetProperty(CombatItemProperties.CooldownTicks, 0);
        ship.SetProperty(CombatItemProperties.Radius, shipSpec.Radius);
        ship.SetProperty(CombatItemProperties.Score, 0);
        ship.SetProperty(CombatItemProperties.TeamId, shipSpec.TeamId);
        ship.SetProperty(CombatItemProperties.IsBot, shipSpec.IsBot);
        ship.SetProperty(CombatItemProperties.FiringFlashTicks, 0);
        ship.SetProperty(CombatItemProperties.HitFlashTicks, 0);
    }

    private void SpawnMeteorite(MeteoriteSpawnSpec meteoriteSpec)
    {
        GameItemCreationSpecification specification = new(
            meteoriteSpec.ItemId,
            CombatItemProperties.MeteoriteType,
            new Vector([meteoriteSpec.PositionX, meteoriteSpec.PositionY]),
            new Vector([0, 0]));
        new CreateGameItemPipeline(_scope, specification).Build().Execute();

        IMutableGameItem meteorite = _scope.GetItem(meteoriteSpec.ItemId).RequireMutable();
        meteorite.SetProperty(CombatItemProperties.Radius, meteoriteSpec.Radius);
    }
}

public sealed class AdvanceMatchTickCommand(
    IScope scope,
    MatchId matchId,
    int pickupSpawnIntervalTicks,
    int pickupHealAmount,
    Action<MatchCompletionEvent>? onMatchCompleted = null) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly int _pickupSpawnIntervalTicks = Math.Max(30, pickupSpawnIntervalTicks);
    private readonly int _pickupHealAmount = Math.Max(5, pickupHealAmount);

    public void Execute()
    {
        if (!_scope.Contains(CombatItemProperties.MatchMetaItemId))
        {
            return;
        }

        IMutableGameItem meta = _scope.GetItem(CombatItemProperties.MatchMetaItemId).RequireMutable();
        string currentStatus = CombatVectorMath.ReadStringProperty(meta, CombatItemProperties.MatchStatus, "Active");
        if (!string.Equals(currentStatus, "Active", StringComparison.Ordinal))
        {
            return;
        }

        int arenaWidth = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ArenaWidth, 1200);
        int arenaHeight = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.ArenaHeight, 800);
        int nextTick = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MatchTick, 0) + 1;
        int maxTicks = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MaxTicks, 1800);

        ImmutableArray<string> shipIds = GetItemIdsByType(CombatItemProperties.ShipType);
        ImmutableArray<string> meteoriteIds = GetItemIdsByType(CombatItemProperties.MeteoriteType);
        ImmutableArray<string> torpedoIds = GetItemIdsByType(CombatItemProperties.TorpedoType);
        ImmutableArray<string> pickupIds = GetItemIdsByType(CombatItemProperties.PickupType);

        AdvanceShips(shipIds, arenaWidth, arenaHeight);
        ResolveShipMeteoriteCollisions(shipIds, meteoriteIds, arenaWidth, arenaHeight);
        ResolveShipPickupCollisions(shipIds, pickupIds);
        AdvanceAndResolveTorpedoes(torpedoIds, shipIds, meteoriteIds, arenaWidth, arenaHeight);
        TrySpawnPickup(nextTick, arenaWidth, arenaHeight);

        meta.SetProperty(CombatItemProperties.MatchTick, nextTick);
        EvaluateWinCondition(meta, shipIds, nextTick, maxTicks);
    }

    private ImmutableArray<string> GetItemIdsByType(string domainType) =>
        _scope.ItemIds
            .Where(itemId => string.Equals(
                CombatVectorMath.ReadStringProperty(_scope.GetItem(itemId), GameItemProperty.DomainType, string.Empty),
                domainType,
                StringComparison.Ordinal))
            .ToImmutableArray();

    private void AdvanceShips(ImmutableArray<string> shipIds, int arenaWidth, int arenaHeight)
    {
        _ = shipIds.Aggregate(0, (count, shipId) =>
        {
            IMutableGameItem ship = _scope.GetItem(shipId).RequireMutable();
            int health = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0);
            int cooldown = Math.Max(0, CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.CooldownTicks, 0) - 1);
            int firingFlash = Math.Max(0, CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.FiringFlashTicks, 0) - 1);
            int hitFlash = Math.Max(0, CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.HitFlashTicks, 0) - 1);

            ship.SetProperty(CombatItemProperties.CooldownTicks, cooldown);
            ship.SetProperty(CombatItemProperties.FiringFlashTicks, firingFlash);
            ship.SetProperty(CombatItemProperties.HitFlashTicks, hitFlash);

            if (health > 0)
            {
                Vector position = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position);
                Vector speed = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Speed);
                int radius = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                Vector nextPosition = CombatVectorMath.ClampToArena(position + speed, arenaWidth, arenaHeight, radius);
                ship.SetProperty(GameItemProperty.Position, nextPosition);
            }

            return count + 1;
        });
    }

    private void ResolveShipMeteoriteCollisions(
        ImmutableArray<string> shipIds,
        ImmutableArray<string> meteoriteIds,
        int arenaWidth,
        int arenaHeight)
    {
        _ = shipIds
            .SelectMany(shipId => meteoriteIds.Select(meteoriteId => (shipId, meteoriteId)))
            .Aggregate(0, (count, pair) =>
            {
                IMutableGameItem ship = _scope.GetItem(pair.shipId).RequireMutable();
                IReadOnlyGameItem meteorite = _scope.GetItem(pair.meteoriteId);
                if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0) <= 0)
                {
                    return count;
                }

                Vector shipPosition = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position);
                Vector meteoritePosition = CombatVectorMath.ReadVectorProperty(meteorite, GameItemProperty.Position);
                int shipRadius = CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                int meteoriteRadius = CombatVectorMath.ReadIntProperty(meteorite, CombatItemProperties.Radius, 34);
                int minDistance = shipRadius + meteoriteRadius;

                if (CombatVectorMath.ComputeDistanceSquared(shipPosition, meteoritePosition) < minDistance * minDistance)
                {
                    int deltaX = shipPosition.Coordinates[0] - meteoritePosition.Coordinates[0];
                    int deltaY = shipPosition.Coordinates[1] - meteoritePosition.Coordinates[1];
                    double length = Math.Max(1.0, Math.Sqrt((double)deltaX * deltaX + (double)deltaY * deltaY));
                    int pushX = (int)Math.Round(deltaX / length * (minDistance + 4));
                    int pushY = (int)Math.Round(deltaY / length * (minDistance + 4));
                    Vector pushedPosition = CombatVectorMath.ClampToArena(
                        meteoritePosition + new Vector([pushX, pushY]),
                        arenaWidth,
                        arenaHeight,
                        shipRadius);
                    ship.SetProperty(GameItemProperty.Position, pushedPosition);
                    ship.SetProperty(CombatItemProperties.Thrust, 0);
                    ship.SetProperty(GameItemProperty.Speed, new Vector([0, 0]));
                }

                return count + 1;
            });
    }

    private void ResolveShipPickupCollisions(ImmutableArray<string> shipIds, ImmutableArray<string> pickupIds)
    {
        _ = pickupIds.Aggregate(0, (count, pickupId) =>
        {
            if (!_scope.Contains(pickupId))
            {
                return count;
            }

            IReadOnlyGameItem pickup = _scope.GetItem(pickupId);
            Vector pickupPosition = CombatVectorMath.ReadVectorProperty(pickup, GameItemProperty.Position);
            int pickupRadius = CombatVectorMath.ReadIntProperty(pickup, CombatItemProperties.Radius, 16);

            string? collectorShipId = shipIds.FirstOrDefault(shipId =>
            {
                IReadOnlyGameItem ship = _scope.GetItem(shipId);
                if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0) <= 0)
                {
                    return false;
                }

                int combinedRadius = pickupRadius + CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                Vector shipPosition = CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position);
                return CombatVectorMath.ComputeDistanceSquared(shipPosition, pickupPosition) <= combinedRadius * combinedRadius;
            });

            if (collectorShipId is not null)
            {
                IMutableGameItem collector = _scope.GetItem(collectorShipId).RequireMutable();
                int maxHealth = CombatVectorMath.ReadIntProperty(collector, CombatItemProperties.MaxHealth, 100);
                int updatedHealth = Math.Min(maxHealth, CombatVectorMath.ReadIntProperty(collector, CombatItemProperties.Health, 0) + _pickupHealAmount);
                int updatedScore = CombatVectorMath.ReadIntProperty(collector, CombatItemProperties.Score, 0) + 1;
                collector.SetProperty(CombatItemProperties.Health, updatedHealth);
                collector.SetProperty(CombatItemProperties.Score, updatedScore);
                _scope.Unregister(pickupId);
            }

            return count + 1;
        });
    }

    private void AdvanceAndResolveTorpedoes(
        ImmutableArray<string> torpedoIds,
        ImmutableArray<string> shipIds,
        ImmutableArray<string> meteoriteIds,
        int arenaWidth,
        int arenaHeight)
    {
        _ = torpedoIds.Aggregate(0, (count, torpedoId) =>
        {
            if (!_scope.Contains(torpedoId))
            {
                return count;
            }

            IMutableGameItem torpedo = _scope.GetItem(torpedoId).RequireMutable();
            Vector nextPosition = CombatVectorMath.ReadVectorProperty(torpedo, GameItemProperty.Position)
                + CombatVectorMath.ReadVectorProperty(torpedo, GameItemProperty.Speed);
            int remainingLifetime = CombatVectorMath.ReadIntProperty(torpedo, CombatItemProperties.RemainingLifetimeTicks, 0) - 1;
            bool outOfBounds = nextPosition.Coordinates[0] < 0
                || nextPosition.Coordinates[1] < 0
                || nextPosition.Coordinates[0] > arenaWidth
                || nextPosition.Coordinates[1] > arenaHeight;

            if (remainingLifetime <= 0 || outOfBounds)
            {
                _scope.Unregister(torpedoId);
                return count + 1;
            }

            torpedo.SetProperty(GameItemProperty.Position, nextPosition);
            torpedo.SetProperty(CombatItemProperties.RemainingLifetimeTicks, remainingLifetime);

            int torpedoRadius = CombatVectorMath.ReadIntProperty(torpedo, CombatItemProperties.Radius, 8);
            bool hitMeteorite = meteoriteIds.Any(meteoriteId =>
            {
                IReadOnlyGameItem meteorite = _scope.GetItem(meteoriteId);
                int combinedRadius = torpedoRadius + CombatVectorMath.ReadIntProperty(meteorite, CombatItemProperties.Radius, 34);
                return CombatVectorMath.ComputeDistanceSquared(
                    nextPosition,
                    CombatVectorMath.ReadVectorProperty(meteorite, GameItemProperty.Position)) <= combinedRadius * combinedRadius;
            });

            if (hitMeteorite)
            {
                _scope.Unregister(torpedoId);
                return count + 1;
            }

            string torpedoOwner = CombatVectorMath.ReadStringProperty(torpedo, GameItemProperty.Owner, string.Empty);
            string? hitShipId = shipIds.FirstOrDefault(shipId =>
            {
                IReadOnlyGameItem ship = _scope.GetItem(shipId);
                if (CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0) <= 0)
                {
                    return false;
                }

                string shipOwner = CombatVectorMath.ReadStringProperty(ship, GameItemProperty.Owner, string.Empty);
                if (!string.IsNullOrEmpty(torpedoOwner) && string.Equals(torpedoOwner, shipOwner, StringComparison.Ordinal))
                {
                    return false;
                }

                int combinedRadius = torpedoRadius + CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Radius, 22);
                return CombatVectorMath.ComputeDistanceSquared(
                    nextPosition,
                    CombatVectorMath.ReadVectorProperty(ship, GameItemProperty.Position)) <= combinedRadius * combinedRadius;
            });

            if (hitShipId is not null)
            {
                int damage = CombatVectorMath.ReadIntProperty(torpedo, CombatItemProperties.Damage, 20);
                IMutableGameItem hitShip = _scope.GetItem(hitShipId).RequireMutable();
                int updatedHealth = Math.Max(0, CombatVectorMath.ReadIntProperty(hitShip, CombatItemProperties.Health, 0) - damage);
                hitShip.SetProperty(CombatItemProperties.Health, updatedHealth);
                hitShip.SetProperty(CombatItemProperties.HitFlashTicks, 5);
                AwardHitScore(shipIds, torpedoOwner, updatedHealth == 0 ? 3 : 1);
                _scope.Unregister(torpedoId);
            }

            return count + 1;
        });
    }

    private void AwardHitScore(ImmutableArray<string> shipIds, string shooterOwner, int points)
    {
        if (string.IsNullOrWhiteSpace(shooterOwner))
        {
            return;
        }

        string? shooterShipId = shipIds.FirstOrDefault(shipId =>
            string.Equals(
                CombatVectorMath.ReadStringProperty(_scope.GetItem(shipId), GameItemProperty.Owner, string.Empty),
                shooterOwner,
                StringComparison.Ordinal));
        if (shooterShipId is not null)
        {
            IMutableGameItem shooter = _scope.GetItem(shooterShipId).RequireMutable();
            shooter.SetProperty(
                CombatItemProperties.Score,
                CombatVectorMath.ReadIntProperty(shooter, CombatItemProperties.Score, 0) + points);
        }
    }

    private void TrySpawnPickup(int nextTick, int arenaWidth, int arenaHeight)
    {
        if (nextTick % _pickupSpawnIntervalTicks != 0 || GetItemIdsByType(CombatItemProperties.PickupType).Length > 0)
        {
            return;
        }

        int offsetX = (nextTick * 17) % Math.Max(200, arenaWidth - 240) + 120;
        int offsetY = (nextTick * 31) % Math.Max(160, arenaHeight - 200) + 100;
        string pickupId = $"pickup-{nextTick}";
        GameItemCreationSpecification specification = new(
            pickupId,
            CombatItemProperties.PickupType,
            new Vector([offsetX, offsetY]),
            new Vector([0, 0]));
        new CreateGameItemPipeline(_scope, specification).Build().Execute();
        _scope.GetItem(pickupId).RequireMutable().SetProperty(CombatItemProperties.Radius, 16);
    }

    private void EvaluateWinCondition(IMutableGameItem meta, ImmutableArray<string> shipIds, int currentTick, int maxTicks)
    {
        if (shipIds.Length == 0)
        {
            return;
        }

        ImmutableArray<IReadOnlyGameItem> aliveShips = shipIds
            .Select(_scope.GetItem)
            .Where(ship => CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0) > 0)
            .ToImmutableArray();

        if (aliveShips.Length <= 1 && shipIds.Length >= 2)
        {
            string? winnerId = aliveShips.Length == 1
                ? CombatVectorMath.ReadStringProperty(aliveShips[0], GameItemProperty.Owner, string.Empty)
                : null;
            CompleteMatch(meta, winnerId, aliveShips.Length == 1 ? "ShipDestroyed" : "Draw", currentTick);
            return;
        }

        if (currentTick >= maxTicks)
        {
            IReadOnlyGameItem[] orderedShips = shipIds
                .Select(_scope.GetItem)
                .OrderByDescending(ship => CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Health, 0))
                .ThenByDescending(ship => CombatVectorMath.ReadIntProperty(ship, CombatItemProperties.Score, 0))
                .ToArray();
            bool isDraw = orderedShips.Length >= 2
                && CombatVectorMath.ReadIntProperty(orderedShips[0], CombatItemProperties.Health, 0)
                    == CombatVectorMath.ReadIntProperty(orderedShips[1], CombatItemProperties.Health, 0)
                && CombatVectorMath.ReadIntProperty(orderedShips[0], CombatItemProperties.Score, 0)
                    == CombatVectorMath.ReadIntProperty(orderedShips[1], CombatItemProperties.Score, 0);
            string? winnerId = isDraw
                ? null
                : CombatVectorMath.ReadStringProperty(orderedShips[0], GameItemProperty.Owner, string.Empty);
            CompleteMatch(meta, winnerId, isDraw ? "Draw" : "TimeLimit", currentTick);
        }
    }

    private void CompleteMatch(IMutableGameItem meta, string? winnerPlayerId, string reason, int finalTick)
    {
        meta.SetProperty(CombatItemProperties.MatchStatus, "Completed");
        meta.SetProperty(CombatItemProperties.WinnerPlayerId, winnerPlayerId ?? string.Empty);
        meta.SetProperty(CombatItemProperties.CompletionReason, reason);
        onMatchCompleted?.Invoke(new MatchCompletionEvent(matchId, winnerPlayerId, reason, finalTick));
    }
}

public sealed class ForfeitMatchCommand(
    IScope scope,
    MatchId matchId,
    string forfeitingPlayerId,
    Action<MatchCompletionEvent>? onMatchCompleted = null) : ICommand
{
    private readonly IScope _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    private readonly string _forfeitingPlayerId = forfeitingPlayerId ?? throw new ArgumentNullException(nameof(forfeitingPlayerId));

    public void Execute()
    {
        if (!_scope.Contains(CombatItemProperties.MatchMetaItemId))
        {
            return;
        }

        IMutableGameItem meta = _scope.GetItem(CombatItemProperties.MatchMetaItemId).RequireMutable();
        if (!string.Equals(CombatVectorMath.ReadStringProperty(meta, CombatItemProperties.MatchStatus, "Active"), "Active", StringComparison.Ordinal))
        {
            return;
        }

        IReadOnlyGameItem[] ships = _scope.ItemIds
            .Select(_scope.GetItem)
            .Where(item => string.Equals(
                CombatVectorMath.ReadStringProperty(item, GameItemProperty.DomainType, string.Empty),
                CombatItemProperties.ShipType,
                StringComparison.Ordinal))
            .ToArray();

        _ = ships
            .Where(ship => string.Equals(
                CombatVectorMath.ReadStringProperty(ship, GameItemProperty.Owner, string.Empty),
                _forfeitingPlayerId,
                StringComparison.Ordinal))
            .Aggregate(0, (count, ship) =>
            {
                ship.RequireMutable().SetProperty(CombatItemProperties.Health, 0);
                return count + 1;
            });

        IReadOnlyGameItem? opponentShip = ships.FirstOrDefault(ship =>
            !string.Equals(
                CombatVectorMath.ReadStringProperty(ship, GameItemProperty.Owner, string.Empty),
                _forfeitingPlayerId,
                StringComparison.Ordinal));
        string? winnerId = opponentShip is null
            ? null
            : CombatVectorMath.ReadStringProperty(opponentShip, GameItemProperty.Owner, string.Empty);
        int currentTick = CombatVectorMath.ReadIntProperty(meta, CombatItemProperties.MatchTick, 0);

        meta.SetProperty(CombatItemProperties.MatchStatus, "Completed");
        meta.SetProperty(CombatItemProperties.WinnerPlayerId, winnerId ?? string.Empty);
        meta.SetProperty(CombatItemProperties.CompletionReason, "PlayerForfeited");
        onMatchCompleted?.Invoke(new MatchCompletionEvent(matchId, winnerId, "PlayerForfeited", currentTick));
    }
}
