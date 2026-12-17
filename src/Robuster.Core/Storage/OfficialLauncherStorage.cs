using System.Text;
using Microsoft.Data.Sqlite;
using Robuster.Core.Paths;
using Serilog;

namespace Robuster.Core.Storage;

/// <summary>
/// Read-only access to the storage of the official SS14 launcher family
/// (standalone launcher, Steam "Space Station 14 Playtest", forks that rename their folder).
///
/// The official launcher keeps everything in one SQLite file whose name and location vary,
/// and its schema changes between versions, so we never hard-code a table layout here:
/// callers enumerate tables/columns through PRAGMA and resolve names loosely.
/// </summary>
internal static class OfficialLauncherStorage
{
    private static readonly ILogger Logger = Log.ForContext(typeof(OfficialLauncherStorage));

    private static readonly string[] KnownDirNames =
    [
        "SS14.Launcher",
        "Space Station 14",
        @"Space Station 14\launcher",
        @"Space Station 14\data",
        "Space Station 14 Playtest",
        "SpaceStation14",
        "SpaceStation14Playtest",
        "SS14"
    ];

    internal static readonly string[] DbFileNames =
    [
        "launcher.db", "accounts.db", "settings.db",
        "launcher.sqlite", "launcher.sqlite3", "client.db", "ss14.db"
    ];

    /// <summary>Candidate storage directories, most specific first, de-duplicated.</summary>
    internal static IEnumerable<string> EnumerateStorageDirs()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in new[] { appData, localAppData, Path.Combine(userProfile, ".ss14") })
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            foreach (var name in KnownDirNames)
            {
                var dir = Path.Combine(root, name);
                if (Directory.Exists(dir) && seen.Add(dir))
                    yield return dir;
            }
        }

        // Anything under APPDATA/LOCALAPPDATA that smells like an SS14 launcher and really holds
        // a launcher database. This is what catches the Steam playtest build and renamed forks.
        foreach (var root in new[] { appData, localAppData })
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            foreach (var dir in DiscoverByContent(root))
                if (seen.Add(dir))
                    yield return dir;
        }
    }

    private static IEnumerable<string> DiscoverByContent(string root)
    {
        IEnumerable<string> topDirs;
        try { topDirs = Directory.EnumerateDirectories(root); }
        catch { yield break; }

        foreach (var dir in topDirs)
        {
            var name = Path.GetFileName(dir);
            if (string.Equals(name, LauncherPaths.AppFolderName, StringComparison.OrdinalIgnoreCase))
                continue; // never read our own storage as an import source

            var looksLikeSs14 =
                name.Contains("SS14", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Space Station", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Robust", StringComparison.OrdinalIgnoreCase);
            if (!looksLikeSs14) continue;

            if (HasLauncherDb(dir))
            {
                yield return dir;
                continue;
            }

            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(dir); }
            catch { continue; }

            foreach (var child in children)
                if (HasLauncherDb(child))
                    yield return child;
        }
    }

    private static bool HasLauncherDb(string dir)
        => DbFileNames.Any(file => File.Exists(Path.Combine(dir, file)));

    internal static IEnumerable<string> EnumerateDatabases()
    {
        foreach (var dir in EnumerateStorageDirs())
        {
            foreach (var file in DbFileNames)
            {
                var path = Path.Combine(dir, file);
                if (File.Exists(path)) yield return path;
            }
        }
    }

    /// <summary>
    /// Opens a foreign launcher database without modifying it. The official launcher runs in WAL
    /// mode: a read-only open fails when the -shm file is missing, and a read-write open could hit
    /// a live file. So try read-only first, then fall back to a temporary snapshot of db + -wal + -shm.
    /// </summary>
    internal static SqliteConnection? OpenReadOnly(string dbPath)
    {
        try
        {
            var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            conn.Open();
            return conn;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Read-only open failed for {DbPath}, trying a temporary snapshot", dbPath);
        }

        string? snapshot = null;
        try
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "RobusterLauncherImport-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            snapshot = Path.Combine(tempDir, Path.GetFileName(dbPath));

            File.Copy(dbPath, snapshot, overwrite: true);
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                var sidecar = dbPath + suffix;
                if (File.Exists(sidecar))
                    File.Copy(sidecar, snapshot + suffix, overwrite: true);
            }

            var conn = new SqliteConnection($"Data Source={snapshot};Mode=ReadWrite");
            conn.Open();
            return conn;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Snapshot open failed for {DbPath}", dbPath);
            DeleteSnapshotDir(snapshot);
        }

        return null;
    }

    private static void DeleteSnapshotDir(string? snapshot)
    {
        if (snapshot == null) return;
        try
        {
            var dir = Path.GetDirectoryName(snapshot);
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // Leftovers in TEMP are harmless.
        }
    }

    internal static List<string> ListTables(SqliteConnection conn)
    {
        var tables = new List<string>();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var name = ReadText(reader.GetValue(0));
                if (!string.IsNullOrWhiteSpace(name)) tables.Add(name!);
            }
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to list tables");
        }

        return tables;
    }

    internal static List<string> ListColumns(SqliteConnection conn, string table)
    {
        var columns = new List<string>();
        try
        {
            using var cmd = conn.CreateCommand();
            // Table names come from sqlite_master, so they are existing identifiers.
            cmd.CommandText = $"PRAGMA table_info({Quote(table)})";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var name = ReadText(reader.GetValue(1));
                if (!string.IsNullOrWhiteSpace(name)) columns.Add(name!);
            }
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to list columns of {Table}", table);
        }

        return columns;
    }

    /// <summary>Read a single value from a key/value Config table, whatever it is called.</summary>
    internal static string? ReadConfigValue(SqliteConnection conn, string key)
    {
        foreach (var table in ListTables(conn))
        {
            var columns = ListColumns(conn, table);
            if (columns.Count == 0) continue;

            var keyCol = PickColumn(columns, "key", "name", "id");
            var valueCol = PickColumn(columns, "value", "data", "payload");
            if (keyCol == null || valueCol == null) continue;

            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT {Quote(valueCol)} FROM {Quote(table)} WHERE {Quote(keyCol)} = @key";
                cmd.Parameters.AddWithValue("@key", key);
                if (cmd.ExecuteScalar() is { } raw && raw is not DBNull)
                    return ReadText(raw);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Failed to read key {Key} from {Table}", key, table);
            }
        }

        return null;
    }

    internal static string? PickColumn(List<string> columns, params string[] candidates)
    {
        foreach (var candidate in candidates)
        foreach (var column in columns)
            if (Normalize(column) == Normalize(candidate)) return column;

        // Last resort: a column that starts with the wanted name (e.g. "token_expires_at").
        foreach (var candidate in candidates)
        foreach (var column in columns)
            if (Normalize(column).StartsWith(Normalize(candidate), StringComparison.Ordinal)) return column;

        return null;
    }

    internal static string Normalize(string value)
        => value.Replace("_", " ").Replace("-", " ").Trim().ToLowerInvariant();

    internal static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"")}\"";

    internal static string? ReadText(object? value) => value switch
    {
        null or DBNull => null,
        string s => s,
        byte[] bytes => Encoding.UTF8.GetString(bytes),
        _ => value.ToString()
    };

    internal static Guid? ParseGuid(object? value) => value switch
    {
        null or DBNull => null,
        byte[] { Length: 16 } bytes => new Guid(bytes),
        byte[] bytes => Guid.TryParse(Encoding.UTF8.GetString(bytes), out var fromBlob) ? fromBlob : null,
        _ => Guid.TryParse(value.ToString(), out var parsed) ? parsed : null
    };
}
