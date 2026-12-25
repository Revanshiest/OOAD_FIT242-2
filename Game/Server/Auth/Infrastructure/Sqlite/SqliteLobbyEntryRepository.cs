using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using Microsoft.Data.Sqlite;

namespace GameServer.Auth.Infrastructure.Sqlite;

public sealed class SqliteLobbyEntryRepository(SqliteAuthDatabase database) : ILobbyEntryRepository
{
    private const string UpsertEntrySql =
        "INSERT INTO lobby_entries (session_id, player_id, entered_at_utc, session_expires_at_utc) "
        + "VALUES ($sessionId, $playerId, $enteredAt, $expiresAt) "
        + "ON CONFLICT(session_id) DO UPDATE SET entered_at_utc = excluded.entered_at_utc, session_expires_at_utc = excluded.session_expires_at_utc;";

    private const string SelectBySessionIdSql =
        "SELECT player_id, session_id, entered_at_utc, session_expires_at_utc FROM lobby_entries WHERE session_id = $sessionId LIMIT 1;";

    private const string DeleteBySessionIdSql =
        "DELETE FROM lobby_entries WHERE session_id = $sessionId;";

    private readonly SqliteAuthDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public void Save(LobbyEntry lobbyEntry)
    {
        ArgumentNullException.ThrowIfNull(lobbyEntry);

        _ = _database.ExecuteNonQuery(UpsertEntrySql, parameters =>
        {
            _ = parameters.AddWithValue("$sessionId", lobbyEntry.SessionId.ToString());
            _ = parameters.AddWithValue("$playerId", lobbyEntry.PlayerId.Value);
            _ = parameters.AddWithValue("$enteredAt", SqliteAuthDatabase.FormatTimestamp(lobbyEntry.EnteredAtUtc));
            _ = parameters.AddWithValue("$expiresAt", SqliteAuthDatabase.FormatTimestamp(lobbyEntry.SessionExpiresAtUtc));
        });
    }

    public Option<LobbyEntry> FindBySessionId(SessionId sessionId) =>
        _database.QueryFirstOrNone(
            SelectBySessionIdSql,
            parameters => _ = parameters.AddWithValue("$sessionId", sessionId.ToString()),
            MapEntry);

    public void RemoveBySessionId(SessionId sessionId) =>
        _ = _database.ExecuteNonQuery(
            DeleteBySessionIdSql,
            parameters => _ = parameters.AddWithValue("$sessionId", sessionId.ToString()));

    private static LobbyEntry MapEntry(SqliteDataReader reader) =>
        new(
            PlayerId.Parse(reader.GetString(0)),
            new SessionId(Guid.Parse(reader.GetString(1))),
            SqliteAuthDatabase.ParseTimestamp(reader.GetString(2)),
            SqliteAuthDatabase.ParseTimestamp(reader.GetString(3)));
}
