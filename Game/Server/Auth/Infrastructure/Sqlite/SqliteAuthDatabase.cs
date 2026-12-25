using System.Reflection;
using GameServer.Auth.Domain;
using Microsoft.Data.Sqlite;

namespace GameServer.Auth.Infrastructure.Sqlite;

public sealed class SqliteAuthDatabase
{
    private const string SchemaResourceName = "Game.Server.Auth.Infrastructure.Sqlite.SqliteAuthSchema.sql";
    private const string TimestampFormat = "O";

    private readonly string _connectionString;
    private readonly object _writeGate = new();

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

        lock (_writeGate)
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = commandText;
            bindParameters(command.Parameters);
            return command.ExecuteNonQuery();
        }
    }

    public Option<TResult> QueryFirstOrNone<TResult>(
        string commandText,
        Action<SqliteParameterCollection> bindParameters,
        Func<SqliteDataReader, TResult> mapRow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandText);
        ArgumentNullException.ThrowIfNull(bindParameters);
        ArgumentNullException.ThrowIfNull(mapRow);

        using SqliteConnection connection = OpenConnection();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = commandText;
        bindParameters(command.Parameters);

        using SqliteDataReader reader = command.ExecuteReader();
        return reader.Read()
            ? Option<TResult>.Some(mapRow(reader))
            : Option<TResult>.None;
    }

    public static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToUniversalTime().ToString(TimestampFormat, System.Globalization.CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseTimestamp(string rawTimestamp) =>
        DateTimeOffset.Parse(rawTimestamp, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

    private SqliteConnection OpenConnection()
    {
        SqliteConnection connection = new(_connectionString);
        connection.Open();
        using SqliteCommand pragmaCommand = connection.CreateCommand();
        pragmaCommand.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
        _ = pragmaCommand.ExecuteNonQuery();
        return connection;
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
