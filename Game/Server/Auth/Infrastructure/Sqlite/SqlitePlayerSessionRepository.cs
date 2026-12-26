using System.Collections.Immutable;
using System.Security.Cryptography;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using Microsoft.Data.Sqlite;

namespace GameServer.Auth.Infrastructure.Sqlite;

public sealed class SqlitePlayerSessionRepository(SqliteAuthDatabase database) : IPlayerSessionRepository
{
    private const string InsertSessionSql =
        "INSERT INTO player_sessions (session_id, player_id, token_hash, issued_at_utc, expires_at_utc, status) "
        + "VALUES ($sessionId, $playerId, $tokenHash, $issuedAt, $expiresAt, $status);";

    private const string SelectColumnsSql =
        "SELECT session_id, player_id, token_hash, issued_at_utc, expires_at_utc, status FROM player_sessions ";

    private const string UpdateSessionSql =
        "UPDATE player_sessions SET status = $nextStatus, expires_at_utc = $nextExpiry "
        + "WHERE session_id = $sessionId AND status = $expectedStatus AND expires_at_utc = $expectedExpiry "
        + "AND player_id = $playerId AND token_hash = $tokenHash AND issued_at_utc = $issuedAt;";

    private readonly SqliteAuthDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public void Save(PlayerSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _ = _database.ExecuteNonQuery(InsertSessionSql, parameters =>
        {
            _ = parameters.AddWithValue("$sessionId", session.SessionId.ToString());
            _ = parameters.AddWithValue("$playerId", session.PlayerId.Value);
            _ = parameters.AddWithValue("$tokenHash", session.TokenHash.ToArray());
            _ = parameters.AddWithValue("$issuedAt", SqliteAuthDatabase.FormatTimestamp(session.IssuedAtUtc));
            _ = parameters.AddWithValue("$expiresAt", SqliteAuthDatabase.FormatTimestamp(session.ExpiresAtUtc));
            _ = parameters.AddWithValue("$status", SqliteLifecycleStateMapper.Encode(session.LifecycleState.Status));
        });
    }

    public Option<PlayerSession> FindBySessionId(SessionId sessionId) =>
        _database.QueryFirstOrNone(
            SelectColumnsSql + "WHERE session_id = $sessionId LIMIT 1;",
            parameters => _ = parameters.AddWithValue("$sessionId", sessionId.ToString()),
            MapSession);

    public Option<PlayerSession> FindByTokenHash(ImmutableArray<byte> tokenHash) =>
        tokenHash.IsDefaultOrEmpty
            ? Option<PlayerSession>.None
            : _database.QueryFirstOrNone(
                SelectColumnsSql + "WHERE token_hash = $tokenHash LIMIT 1;",
                parameters => _ = parameters.AddWithValue("$tokenHash", tokenHash.ToArray()),
                MapSession)
            .Bind(session => CryptographicOperations.FixedTimeEquals(session.TokenHash.AsSpan(), tokenHash.AsSpan())
                ? Option<PlayerSession>.Some(session)
                : Option<PlayerSession>.None);

    public bool TryUpdate(PlayerSession expectedCurrent, PlayerSession updatedSession)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrent);
        ArgumentNullException.ThrowIfNull(updatedSession);

        if (!expectedCurrent.HasSameIdentity(updatedSession))
        {
            return false;
        }

        int affectedRows = _database.ExecuteNonQuery(UpdateSessionSql, parameters =>
        {
            _ = parameters.AddWithValue("$sessionId", expectedCurrent.SessionId.ToString());
            parameters.AddWithValue("$playerId", expectedCurrent.PlayerId.Value);
            parameters.AddWithValue("$issuedAt", SqliteAuthDatabase.FormatTimestamp(expectedCurrent.IssuedAtUtc));
            parameters.AddWithValue("$tokenHash", expectedCurrent.TokenHash.ToArray());
            parameters.AddWithValue("$expectedExpiry", SqliteAuthDatabase.FormatTimestamp(expectedCurrent.ExpiresAtUtc));
            parameters.AddWithValue("$nextExpiry", SqliteAuthDatabase.FormatTimestamp(updatedSession.ExpiresAtUtc));
            _ = parameters.AddWithValue("$expectedStatus", SqliteLifecycleStateMapper.Encode(expectedCurrent.LifecycleState.Status));
            _ = parameters.AddWithValue("$nextStatus", SqliteLifecycleStateMapper.Encode(updatedSession.LifecycleState.Status));
        });

        return affectedRows == 1;
    }

    private static PlayerSession MapSession(SqliteDataReader reader) =>
        new(
            new SessionId(Guid.Parse(reader.GetString(0))),
            PlayerId.Parse(reader.GetString(1)),
            ((byte[])reader.GetValue(2)).ToImmutableArray(),
            SqliteAuthDatabase.ParseTimestamp(reader.GetString(3)),
            SqliteAuthDatabase.ParseTimestamp(reader.GetString(4)),
            SqliteLifecycleStateMapper.ToSessionState(reader.GetInt32(5)));
}
