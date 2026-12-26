using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using Microsoft.Data.Sqlite;

namespace GameServer.Auth.Infrastructure.Sqlite;

public sealed class SqliteVerificationChallengeRepository(SqliteAuthDatabase database) : IVerificationChallengeRepository
{
    private const string UpsertChallengeSql =
        "INSERT INTO verification_challenges "
        + "(challenge_id, flow_type, player_id, email, password_salt, password_hash, password_iterations, code_hash, created_at_utc, expires_at_utc, failed_attempts, maximum_attempts, status) "
        + "VALUES ($challengeId, $flowType, $playerId, $email, $salt, $hash, $iterations, $codeHash, $createdAt, $expiresAt, $failedAttempts, $maximumAttempts, $status) "
        + "ON CONFLICT(challenge_id) DO UPDATE SET failed_attempts = excluded.failed_attempts, status = excluded.status;";

    private const string SelectColumnsSql =
        "SELECT challenge_id, flow_type, player_id, email, password_salt, password_hash, password_iterations, code_hash, created_at_utc, expires_at_utc, failed_attempts, maximum_attempts, status "
        + "FROM verification_challenges ";

    private const string UpdateChallengeSql =
        "UPDATE verification_challenges SET failed_attempts = $nextFailedAttempts, status = $nextStatus "
        + "WHERE challenge_id = $challengeId AND failed_attempts = $expectedFailedAttempts AND status = $expectedStatus;";

    private readonly SqliteAuthDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public void RemoveReservation(VerificationChallengeId challengeId) =>
        _database.ExecuteNonQuery("DELETE FROM verification_challenges WHERE challenge_id = $id AND status = $status;",
            parameters =>
            {
                parameters.AddWithValue("$id", challengeId.ToString());
                parameters.AddWithValue("$status", SqliteLifecycleStateMapper.Encode(ChallengeLifecycleStatus.Delivering));
            });

    public void Save(VerificationChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);

        _ = _database.ExecuteNonQuery(UpsertChallengeSql, parameters =>
        {
            _ = parameters.AddWithValue("$challengeId", challenge.ChallengeId.ToString());
            _ = parameters.AddWithValue("$flowType", SqliteLifecycleStateMapper.Encode(challenge.FlowType));
            _ = parameters.AddWithValue("$playerId", challenge.PlayerId.Value);
            _ = parameters.AddWithValue("$email", challenge.Email.Value);
            _ = parameters.AddWithValue("$salt", challenge.PendingPasswordHash.Salt.ToArray());
            _ = parameters.AddWithValue("$hash", challenge.PendingPasswordHash.Hash.ToArray());
            _ = parameters.AddWithValue("$iterations", challenge.PendingPasswordHash.Iterations);
            _ = parameters.AddWithValue("$codeHash", challenge.CodeHash.ToArray());
            _ = parameters.AddWithValue("$createdAt", SqliteAuthDatabase.FormatTimestamp(challenge.CreatedAtUtc));
            _ = parameters.AddWithValue("$expiresAt", SqliteAuthDatabase.FormatTimestamp(challenge.ExpiresAtUtc));
            _ = parameters.AddWithValue("$failedAttempts", challenge.FailedAttempts);
            _ = parameters.AddWithValue("$maximumAttempts", challenge.MaximumAttempts);
            _ = parameters.AddWithValue("$status", SqliteLifecycleStateMapper.Encode(challenge.LifecycleState.Status));
        });
    }

    public Option<VerificationChallenge> FindById(VerificationChallengeId challengeId) =>
        _database.QueryFirstOrNone(
            SelectColumnsSql + "WHERE challenge_id = $challengeId LIMIT 1;",
            parameters => _ = parameters.AddWithValue("$challengeId", challengeId.ToString()),
            MapChallenge);

    public Option<VerificationChallenge> FindLatestByPlayerId(PlayerId playerId) =>
        _database.QueryFirstOrNone(
            SelectColumnsSql + "WHERE player_id = $playerId ORDER BY created_at_utc DESC LIMIT 1;",
            parameters => _ = parameters.AddWithValue("$playerId", playerId.Value),
            MapChallenge);

    public Option<VerificationChallenge> FindLatestByEmail(EmailAddress email) =>
        _database.QueryFirstOrNone(
            SelectColumnsSql + "WHERE email = $email ORDER BY created_at_utc DESC LIMIT 1;",
            parameters => _ = parameters.AddWithValue("$email", email.Value),
            MapChallenge);

    public bool TryUpdate(VerificationChallenge expectedCurrent, VerificationChallenge updatedChallenge)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrent);
        ArgumentNullException.ThrowIfNull(updatedChallenge);

        int affectedRows = _database.ExecuteNonQuery(UpdateChallengeSql, parameters =>
        {
            _ = parameters.AddWithValue("$challengeId", expectedCurrent.ChallengeId.ToString());
            _ = parameters.AddWithValue("$expectedFailedAttempts", expectedCurrent.FailedAttempts);
            _ = parameters.AddWithValue("$expectedStatus", SqliteLifecycleStateMapper.Encode(expectedCurrent.LifecycleState.Status));
            _ = parameters.AddWithValue("$nextFailedAttempts", updatedChallenge.FailedAttempts);
            _ = parameters.AddWithValue("$nextStatus", SqliteLifecycleStateMapper.Encode(updatedChallenge.LifecycleState.Status));
        });

        return affectedRows == 1;
    }

    private static VerificationChallenge MapChallenge(SqliteDataReader reader) =>
        new(
            new VerificationChallengeId(Guid.Parse(reader.GetString(0))),
            SqliteLifecycleStateMapper.ToPurpose(reader.GetInt32(1)),
            PlayerId.Parse(reader.GetString(2)),
            EmailAddress.Parse(reader.GetString(3)),
            new PasswordHash(
                ((byte[])reader.GetValue(4)).ToImmutableArray(),
                ((byte[])reader.GetValue(5)).ToImmutableArray(),
                reader.GetInt32(6)),
            ((byte[])reader.GetValue(7)).ToImmutableArray(),
            SqliteAuthDatabase.ParseTimestamp(reader.GetString(8)),
            SqliteAuthDatabase.ParseTimestamp(reader.GetString(9)),
            reader.GetInt32(10),
            reader.GetInt32(11),
            SqliteLifecycleStateMapper.ToChallengeState(reader.GetInt32(12)));
}
