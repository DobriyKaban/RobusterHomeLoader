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
                SavedPassword TEXT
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

            CREATE TABLE IF NOT EXISTS ServerHealth (
                Address TEXT PRIMARY KEY,
                ForkId TEXT,
                BuildVersion TEXT,
                Verdict TEXT NOT NULL,
                Detail TEXT,
                Failures INTEGER NOT NULL DEFAULT 0,
                LastChecked TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync();

        // Миграция: добавить колонку SavedPassword если её нет (для существующих БД)
        try
        {
            await using var migrate = conn.CreateCommand();
            migrate.CommandText = "ALTER TABLE Accounts ADD COLUMN SavedPassword TEXT";
            await migrate.ExecuteNonQueryAsync();
        }
        catch
        {
            // Колонка уже существует — игнорируем
        }

        _initialized = true;
        _logger.Information("Database initialized successfully at {ConnectionString}", _connectionString);
    }

    public async Task<SqliteConnection> CreateConnectionAsync()
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        return conn;
    }

    public void Dispose() => SqliteConnection.ClearAllPools();
}
