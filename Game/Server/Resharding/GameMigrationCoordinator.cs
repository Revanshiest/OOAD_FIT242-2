namespace GameServer.Resharding;

using System.Text.Json;
using GameServer.Messaging;

public sealed class GameMigrationCoordinator : IGameMigrationCoordinator
{
    private readonly IWorkerMessagePoster _messagePoster;
    private readonly IReshardingTable _reshardingTable;

    public GameMigrationCoordinator(
        IWorkerMessagePoster messagePoster,
        IReshardingTable reshardingTable)
    {
        ArgumentNullException.ThrowIfNull(messagePoster);
        ArgumentNullException.ThrowIfNull(reshardingTable);

        _messagePoster = messagePoster;
        _reshardingTable = reshardingTable;
    }

    public GameMigrationCoordinator(
        IReshardingTable reshardingTable,
        IWorkerMessagePoster messagePoster)
        : this(messagePoster, reshardingTable)
    {
    }

    public void BeginThreadMigration(GameMigrationRequest migrationRequest)
    {
        ArgumentNullException.ThrowIfNull(migrationRequest);
        ArgumentException.ThrowIfNullOrWhiteSpace(migrationRequest.GameId);
        ArgumentOutOfRangeException.ThrowIfNegative(migrationRequest.SourceThreadId);
        ArgumentOutOfRangeException.ThrowIfNegative(migrationRequest.TargetThreadId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(
            migrationRequest.TargetThreadId, _reshardingTable.ThreadCount);
        if (migrationRequest.SourceThreadId == migrationRequest.TargetThreadId)
        {
            throw new ArgumentException("Migration requires distinct source and target workers.", nameof(migrationRequest));
        }

        var migrateOutArguments = JsonSerializer.Serialize(new
        {
            gameId = migrationRequest.GameId,
            targetThreadId = migrationRequest.TargetThreadId
        });

        var migrateOutMessage = new InboundMessage(
            migrationRequest.SourceThreadId,
            migrationRequest.GameId,
            "system",
            ServerCommandNames.MigrateOut,
            migrateOutArguments)
        {
            PublishTransferRoute = () => CompleteThreadMigration(migrationRequest.GameId, migrationRequest.TargetThreadId)
        };

        if (!_messagePoster.TryPost(migrationRequest.SourceThreadId, migrateOutMessage))
        {
            throw new InvalidOperationException($"Source worker '{migrationRequest.SourceThreadId}' rejected the migration request.");
        }
    }

    public void CompleteThreadMigration(string gameId, int targetThreadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        _reshardingTable.SetRoute(gameId, targetThreadId);
    }
}
