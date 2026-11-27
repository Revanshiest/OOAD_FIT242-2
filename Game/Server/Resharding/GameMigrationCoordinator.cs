namespace GameServer.Resharding;

using System.Text.Json;
using GameServer.Messaging;

public interface IWorkerMessagePoster
{
    bool TryPost(int threadId, InboundMessage message);
}

public sealed record GameMigrationRequest(string GameId, int SourceThreadId, int TargetThreadId);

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
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(migrationRequest.TargetThreadId, _reshardingTable.ThreadCount);
        if (migrationRequest.SourceThreadId == migrationRequest.TargetThreadId)
        {
            throw new ArgumentException("Source and destination workers must differ.", nameof(migrationRequest));
        }

        var sourceThreadId = _reshardingTable.GetOrAddRoute(migrationRequest.GameId, migrationRequest.SourceThreadId);
        if (sourceThreadId != migrationRequest.SourceThreadId)
        {
            throw new InvalidOperationException($"Worker '{migrationRequest.SourceThreadId}' does not own game '{migrationRequest.GameId}'.");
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
            LocalTransfer = new LocalGameTransfer(migrationRequest, _reshardingTable)
        };

        _ = _messagePoster.TryPost(migrationRequest.SourceThreadId, migrateOutMessage)
            ? 0
            : throw new InvalidOperationException($"Source worker '{migrationRequest.SourceThreadId}' rejected the migration request.");
    }

}
