using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using Microsoft.Data.Sqlite;

namespace GameServer.Auth.Infrastructure.Sqlite;

public sealed class SqlitePlayerAccountRepository(SqliteAuthDatabase database) : IPlayerAccountRepository
{
    private const int PrimaryKeyConflict = 1555;
    private const int UniqueIndexConflict = 2067;

    private const string InsertAccountSql =
        "INSERT INTO player_accounts (player_id, email, password_salt, password_hash, password_iterations, created_at_utc, status) "
        + "VALUES ($playerId, $email, $salt, $hash, $iterations, $createdAt, $status);";

    private const string SelectByPlayerIdSql =
        "SELECT player_id, email, password_salt, password_hash, password_iterations, created_at_utc, status "
        + "FROM player_accounts WHERE player_id = $playerId LIMIT 1;";

    private const string SelectByEmailSql =
        "SELECT player_id, email, password_salt, password_hash, password_iterations, created_at_utc, status "
        + "FROM player_accounts WHERE email = $email LIMIT 1;";

    private readonly SqliteAuthDatabase _database =
        database ?? throw new ArgumentNullException(nameof(database));

    public AuthResult<PlayerAccount> TryCreate(PlayerAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        try
        {
            _ = _database.ExecuteNonQuery(InsertAccountSql, parameters =>
            {
                _ = parameters.AddWithValue("$playerId", account.PlayerId.Value);
                _ = parameters.AddWithValue("$email", account.Email.Value);
                _ = parameters.AddWithValue("$salt", account.PasswordHash.Salt.ToArray());
                _ = parameters.AddWithValue("$hash", account.PasswordHash.Hash.ToArray());
                _ = parameters.AddWithValue("$iterations", account.PasswordHash.Iterations);
                _ = parameters.AddWithValue("$createdAt", SqliteAuthDatabase.FormatTimestamp(account.CreatedAtUtc));
                _ = parameters.AddWithValue("$status", SqliteLifecycleStateMapper.Encode(account.LifecycleState.Status));
            });

            return AuthResult<PlayerAccount>.Success(account);
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode == PrimaryKeyConflict
            && ExistsByPlayerId(account.PlayerId))
        {
            return AuthResult<PlayerAccount>.Fail(AuthErrorCode.PlayerIdAlreadyExists, "Player identifier is already registered.");
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode == UniqueIndexConflict
            && ExistsByEmail(account.Email))
        {
            return AuthResult<PlayerAccount>.Fail(AuthErrorCode.EmailAlreadyExists, "Email address is already registered.");
        }
    }

    public Option<PlayerAccount> FindByPlayerId(PlayerId playerId) =>
        _database.QueryFirstOrNone(
            SelectByPlayerIdSql,
            parameters => _ = parameters.AddWithValue("$playerId", playerId.Value),
            MapAccount);

    public Option<PlayerAccount> FindByEmail(EmailAddress email) =>
        _database.QueryFirstOrNone(
            SelectByEmailSql,
            parameters => _ = parameters.AddWithValue("$email", email.Value),
            MapAccount);

    public bool ExistsByPlayerId(PlayerId playerId) => FindByPlayerId(playerId).IsSome;

    public bool ExistsByEmail(EmailAddress email) => FindByEmail(email).IsSome;

    private static PlayerAccount MapAccount(SqliteDataReader reader) =>
        new(
            PlayerId.Parse(reader.GetString(0)),
            EmailAddress.Parse(reader.GetString(1)),
            new PasswordHash(
                ((byte[])reader.GetValue(2)).ToImmutableArray(),
                ((byte[])reader.GetValue(3)).ToImmutableArray(),
                reader.GetInt32(4)),
            SqliteAuthDatabase.ParseTimestamp(reader.GetString(5)),
            SqliteLifecycleStateMapper.ToAccountState(reader.GetInt32(6)));
}
