using Microsoft.Data.Sqlite;
using Robuster.Core.Paths;
using Serilog;

namespace Robuster.Core.Storage;

public class DatabaseService : IDisposable
{
    private readonly string _connectionString;
    private readonly ILogger _logger = Log.ForContext<DatabaseService>();
    private bool _initialized;

    public DatabaseService(string? customDbPath = null)
    {
        var dbPath = customDbPath ?? LauncherPaths.PathLauncherDb;
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;

        await using var conn = await CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS Accounts (
                UserId TEXT PRIMARY KEY,
                Username TEXT NOT NULL,
                Token TEXT NOT NULL,
                TokenExpires TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                IsActive INTEGER NOT NULL DEFAULT 0,
                IsGuest INTEGER NOT NULL DEFAULT 0,
                SavedPassword TEXT,
                ModernHwid TEXT,
                LegacyHwid TEXT
            );

            CREATE TABLE IF NOT EXISTS Config (
                Key TEXT PRIMARY KEY,
                Value TEXT
            );

            CREATE TABLE IF NOT EXISTS Favorites (
                Address TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                AddedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS History (
                Address TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                LastConnected TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS CustomServers (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Address TEXT NOT NULL UNIQUE,
                AddedAt TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync();

        await TryAddColumnAsync(conn, "Accounts", "SavedPassword", "TEXT");
        await TryAddColumnAsync(conn, "Accounts", "ModernHwid", "TEXT");
        await TryAddColumnAsync(conn, "Accounts", "LegacyHwid", "TEXT");

        _initialized = true;
        _logger.Information("Database initialized successfully at {ConnectionString}", _connectionString);
    }

    private static async Task TryAddColumnAsync(SqliteConnection conn, string table, string column, string type)
    {
        try
        {
            await using var migrate = conn.CreateCommand();
            migrate.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {type}";
            await migrate.ExecuteNonQueryAsync();
        }
        catch
        {
        }
    }

    public async Task<SqliteConnection> CreateConnectionAsync()
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        return conn;
    }

    public async Task<int> ExecuteAsync(string sql, params (string Name, object? Value)[] args)
    {
        await using var conn = await CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        Prepare(cmd, sql, args);
        return await cmd.ExecuteNonQueryAsync();
    }

    public async Task<object?> ScalarAsync(string sql, params (string Name, object? Value)[] args)
    {
        await using var conn = await CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        Prepare(cmd, sql, args);
        return await cmd.ExecuteScalarAsync();
    }

    public async Task<List<T>> QueryAsync<T>(string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] args)
    {
        await using var conn = await CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        Prepare(cmd, sql, args);

        var rows = new List<T>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) rows.Add(read(reader));
        return rows;
    }

    public async Task TransactionAsync(params (string Sql, (string Name, object? Value)[] Args)[] steps)
    {
        await using var conn = await CreateConnectionAsync();
        await using var tx = conn.BeginTransaction();

        foreach (var (sql, args) in steps)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            Prepare(cmd, sql, args);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public void Dispose() => SqliteConnection.ClearAllPools();

    private static void Prepare(SqliteCommand cmd, string sql, (string Name, object? Value)[] args)
    {
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }
}
