using System.Text.Json;
using Robuster.Core.Auth;
using Serilog;

namespace Robuster.Core.Storage;

/// <summary>
/// Imports accounts from official SS14 launchers and other known launcher forks.
/// </summary>
public static class LauncherMigrationService
{
    private static readonly ILogger _logger = Log.ForContext(typeof(LauncherMigrationService));

    /// <summary>
    /// Scans known official launcher storage locations and imports accounts.
    /// Returns the number of newly imported accounts.
    /// </summary>
    public static async Task<int> ImportAccountsAsync(AccountRepository repo)
    {
        var imported = 0;
        var existingAccounts = await repo.GetAllAccountsAsync();
        var existingUserIds = new HashSet<Guid>(existingAccounts.Select(a => a.UserId));
        var hasActive = existingAccounts.Any(a => a.IsActive);

        foreach (var source in GetPossibleSourcePaths())
        {
            try
            {
                var accounts = ReadAccountsFromSource(source);
                foreach (var account in accounts)
                {
                    if (!existingUserIds.Contains(account.UserId))
                    {
                        // First imported account becomes active if no active account exists
                        var toSave = !hasActive && imported == 0 && !existingAccounts.Any()
                            ? account with { IsActive = true }
                            : account;
                        await repo.SaveAccountAsync(toSave);
                        existingUserIds.Add(account.UserId);
                        imported++;
                        _logger.Information("Imported account {Username} from {Source}", account.Username, source);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Failed to read accounts from {Source}", source);
            }
        }

        return imported;
    }

    private static IEnumerable<string> GetPossibleSourcePaths()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // Official SS14 launcher (newer versions)
        yield return Path.Combine(appData, "SS14.Launcher");

        // Official SS14 launcher (older versions / data path)
        yield return Path.Combine(appData, "Space Station 14", "launcher");

        // Official SS14 launcher (data subfolder — some forks)
        yield return Path.Combine(appData, "Space Station 14", "data");

        // Local app data variant
        yield return Path.Combine(localAppData, "SS14.Launcher");

        // Local app data — Space Station 14
        yield return Path.Combine(localAppData, "Space Station 14", "launcher");

        // .ss14 config dir (Linux / cross-platform)
        yield return Path.Combine(userProfile, ".ss14", "launcher");
    }

    private static List<Account> ReadAccountsFromSource(string dirPath)
    {
        if (!Directory.Exists(dirPath))
            return [];

        var accounts = new List<Account>();

        // Try JSON format: accounts.json
        var jsonPath = Path.Combine(dirPath, "accounts.json");
        if (File.Exists(jsonPath))
        {
            var json = File.ReadAllText(jsonPath);
            accounts.AddRange(ParseAccountsJson(json));
        }

        // Try SQLite format: accounts.db or settings.db
        foreach (var dbName in new[] { "accounts.db", "settings.db", "launcher.db" })
        {
            var dbPath = Path.Combine(dirPath, dbName);
            if (File.Exists(dbPath))
            {
                accounts.AddRange(ReadAccountsFromSqlite(dbPath));
            }
        }

        return accounts;
    }

    private static List<Account> ParseAccountsJson(string json)
    {
        var accounts = new List<Account>();

        try
        {
            // Try: array of accounts
            var items = JsonSerializer.Deserialize<List<AccountJson>>(json);
            if (items != null)
            {
                foreach (var item in items)
                {
                    var account = item.ToAccount();
                    if (account != null) accounts.Add(account);
                }
                return accounts;
            }
        }
        catch { }

        try
        {
            // Try: wrapped object { "accounts": [...] }
            var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("accounts", out var arr))
            {
                foreach (var element in arr.EnumerateArray())
                {
                    var item = JsonSerializer.Deserialize<AccountJson>(element.GetRawText());
                    if (item?.ToAccount() is { } acc) accounts.Add(acc);
                }
            }
        }
        catch { }

        return accounts;
    }

    private static List<Account> ReadAccountsFromSqlite(string dbPath)
    {
        var accounts = new List<Account>();

        try
        {
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
            conn.Open();

            // Try the same schema as Robuster
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT UserId, Username, Token FROM Accounts";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    accounts.Add(new Account(
                        Guid.Parse(reader.GetString(0)),
                        reader.GetString(1),
                        reader.GetString(2),
                        DateTimeOffset.UtcNow.AddDays(30), // fallback expiry
                        DateTimeOffset.UtcNow
                    ));
                }
                return accounts;
            }
            catch { }

            // Try official launcher's Login table (standard SS14 launcher schema)
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT UserId, UserName, Token, Expires FROM Login";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var userId = Guid.Parse(reader.GetString(0));
                    var username = reader.GetString(1);
                    var token = reader.IsDBNull(2) ? "" : reader.GetString(2);
                    var expires = reader.IsDBNull(3)
                        ? DateTimeOffset.UtcNow.AddDays(30)
                        : DateTimeOffset.Parse(reader.GetString(3));

                    accounts.Add(new Account(userId, username, token, expires, DateTimeOffset.UtcNow));
                }
                if (accounts.Count > 0) return accounts;
            }
            catch { }

            // Try official launcher's Logins table (plural variant)
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT UserId, Username, Token, TokenExpires FROM Logins";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var userId = Guid.Parse(reader.GetString(0));
                    var username = reader.GetString(1);
                    var token = reader.IsDBNull(2) ? "" : reader.GetString(2);
                    var expires = reader.IsDBNull(3)
                        ? DateTimeOffset.UtcNow.AddDays(30)
                        : DateTimeOffset.Parse(reader.GetString(3));

                    accounts.Add(new Account(userId, username, token, expires, DateTimeOffset.UtcNow));
                }
                if (accounts.Count > 0) return accounts;
            }
            catch { }

            // Try official launcher's Users table
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT UserId, Username, Token, TokenExpiry FROM Users";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var userId = Guid.Parse(reader.GetString(0));
                    var username = reader.GetString(1);
                    var token = reader.IsDBNull(2) ? "" : reader.GetString(2);
                    var expires = reader.IsDBNull(3)
                        ? DateTimeOffset.UtcNow.AddDays(30)
                        : DateTimeOffset.Parse(reader.GetString(3));

                    accounts.Add(new Account(userId, username, token, expires, DateTimeOffset.UtcNow));
                }
            }
            catch { }

            // Try Settings table (some forks)
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Value FROM Settings WHERE Key = 'accounts'";
                var result = cmd.ExecuteScalar() as string;
                if (!string.IsNullOrEmpty(result))
                {
                    accounts.AddRange(ParseAccountsJson(result));
                }
            }
            catch { }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to read SQLite accounts from {DbPath}", dbPath);
        }

        return accounts;
    }

    private class AccountJson
    {
        public string? Username { get; set; }
        public string? UserId { get; set; }
        public string? Token { get; set; }
        public string? TokenExpiry { get; set; }
        public string? TokenExpires { get; set; }

        public Account? ToAccount()
        {
            if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(UserId))
                return null;

            if (!Guid.TryParse(UserId, out var userId))
                return null;

            var expiresStr = TokenExpiry ?? TokenExpires;
            var expires = !string.IsNullOrEmpty(expiresStr) && DateTimeOffset.TryParse(expiresStr, out var dt)
                ? dt
                : DateTimeOffset.UtcNow.AddDays(30);

            return new Account(userId, Username, Token ?? "", expires, DateTimeOffset.UtcNow);
        }
    }
}
