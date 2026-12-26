using System.Reflection;
using GameServer.Auth.Ports;
using GameServer.Auth.Domain;
using Microsoft.Data.Sqlite;

namespace GameServer.Auth.Infrastructure.Sqlite;

public sealed class SqliteAuthDatabase : IAuthTransaction
{
    private const string SchemaResourceName = "Game.Server.Auth.Infrastructure.Sqlite.SqliteAuthSchema.sql";
    private const string TimestampFormat = "O";

    private readonly string _connectionString;
    private readonly object _writeGate = new();
    private SqliteTransaction? _transaction;

    public SqliteAuthDatabase(string storageFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageFilePath);

        string fullPath = Path.GetFullPath(storageFilePath.Trim());
        string? directoryPath = Path.GetDirectoryName(fullPath);
        _ = string.IsNullOrEmpty(directoryPath)
            ? null
            : Directory.CreateDirectory(directoryPath);

        SqliteConnectionStringBuilder connectionBuilder = new()
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = 5
        };

        _connectionString = connectionBuilder.ToString();
        InitializeSchema();
    }

    public int ExecuteNonQuery(string commandText, Action<SqliteParameterCollection> bindParameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        ArgumentNullException.ThrowIfNull(bindParameters);

        return WithCommand(commandText, bindParameters, command => command.ExecuteNonQuery());
    }

    public Option<TResult> QueryFirstOrNone<TResult>(
        string commandText,
        Action<SqliteParameterCollection> bindParameters,
        Func<SqliteDataReader, TResult> mapRow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        ArgumentNullException.ThrowIfNull(bindParameters);
        ArgumentNullException.ThrowIfNull(mapRow);
        return WithCommand(commandText, bindParameters, command =>
        {
            using var reader = command.ExecuteReader();
            return reader.Read() ? Option<TResult>.Some(mapRow(reader)) : Option<TResult>.None;
        });
    }

    private TResult WithCommand<TResult>(string sql, Action<SqliteParameterCollection> bind, Func<SqliteCommand, TResult> execute)
    {
        lock (_writeGate)
        {
            using var owned = _transaction is null ? OpenConnection() : null;
            using var command = (_transaction?.Connection ?? owned!).CreateCommand();
            command.Transaction = _transaction;
            command.CommandText = sql;
            bind(command.Parameters);
            return execute(command);
        }
    }

    public TResult Execute<TResult>(Func<TResult> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        lock (_writeGate)
        {
            if (_transaction is not null)
            {
                return operation();
            }

            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();
            _transaction = transaction;
            try
            {
                TResult result = operation();
                transaction.Commit();
                return result;
            }
            finally
            {
                _transaction = null;
            }
        }
    }

    public static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToUniversalTime().ToString(TimestampFormat, System.Globalization.CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseTimestamp(string rawTimestamp) =>
        DateTimeOffset.Parse(rawTimestamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

    private SqliteConnection OpenConnection()
    {
        SqliteConnection connection = new(_connectionString);
        try
        {
            connection.Open();
            using SqliteCommand pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
            pragma.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void InitializeSchema()
    {
        string schemaSql = LoadSchemaScript();
        _ = ExecuteNonQuery(schemaSql, _ => { });
    }

    private static string LoadSchemaScript()
    {
        Assembly assembly = typeof(SqliteAuthDatabase).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(SchemaResourceName)
            ?? throw new InvalidOperationException($"Embedded schema resource '{SchemaResourceName}' was not found.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
