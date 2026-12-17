using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Robuster.Core.Auth;
using Serilog;

namespace Robuster.Core.Storage;

/// <summary>
/// Imports accounts from official SS14 launchers and known launcher forks.
/// See <see cref="OfficialLauncherStorage"/> for how foreign storage is located and read.
/// </summary>
public static class LauncherMigrationService
{
    private static readonly ILogger _logger = Log.ForContext(typeof(LauncherMigrationService));

    /// <summary>
    /// Expiry of a record whose source database has no usable expiry column. It is deliberately not
    /// a guessed future date: an invented one would outrank the official launcher's real, fresher
    /// token during the re-sync below and keep a dead token alive forever.
    /// </summary>
    private static readonly DateTimeOffset UnknownExpiry = DateTimeOffset.MinValue;

    /// <summary>
    /// Scans known official launcher storage locations and imports accounts.
    /// Returns the number of newly imported accounts.
    /// </summary>
    public static async Task<int> ImportAccountsAsync(AccountRepository repo)
        => (await SyncWithOfficialLaunchersAsync(repo)).Imported;

    /// <summary>
    /// Brings our account store in line with the official launchers on disk. This runs on every
    /// startup and again right before a launch, not only on the first one.
    ///
    /// Why re-syncing is mandatory: the official auth server rotates tokens, and using a token
    /// invalidates the previous one. The moment the official launcher refreshes an account, the copy
    /// we imported earlier becomes dead. If we only ever import once, our stored token stays dead
    /// forever, and the game finds out in the middle of the handshake — the server answers the
    /// auth call with 401 (Unauthorized) after the UDP connection is already established.
    /// </summary>
    public static async Task<OfficialLauncherSync> SyncWithOfficialLaunchersAsync(AccountRepository repo)
    {
        var imported = 0;
        var adopted = 0;
        var adoptedUserIds = new List<Guid>();
        var existingAccounts = await repo.GetAllAccountsAsync();
        var byUserId = existingAccounts.ToDictionary(a => a.UserId);
        var hasActive = existingAccounts.Any(a => a.IsActive);
        var bestByUserId = new Dictionary<Guid, Account>();

        foreach (var source in OfficialLauncherStorage.EnumerateStorageDirs())
        {
            try
            {
                var accounts = ReadAccountsFromSource(source);
                if (accounts.Count > 0)
                    _logger.Information("Found {Count} account record(s) in official launcher storage {Source}", accounts.Count, source);

                foreach (var account in accounts)
                {
                    // The same account can live in several tables (the modern Login table and a
                    // legacy copy). Keep the record with the furthest expiry, otherwise an old
                    // expired token wins and the imported account is dead on arrival.
                    if (bestByUserId.TryGetValue(account.UserId, out var current) && current.TokenExpires >= account.TokenExpires)
                        continue;

                    bestByUserId[account.UserId] = account;
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Failed to read accounts from {Source}", source);
            }
        }

        foreach (var official in bestByUserId.Values.OrderByDescending(a => a.TokenExpires))
        {
            if (!byUserId.TryGetValue(official.UserId, out var mine))
            {
                // First imported account becomes active if no active account exists.
                var toSave = !hasActive && imported == 0 && existingAccounts.Count == 0
                    ? official with { IsActive = true }
                    : official;
                await repo.SaveAccountAsync(toSave);
                imported++;
                _logger.Information(
                    "Imported account {Username} from official launcher (token valid until {Expires:u}, has token: {HasToken})",
                    toSave.Username, toSave.TokenExpires, !string.IsNullOrEmpty(toSave.Token));
                continue;
            }

            if (mine.IsGuest || string.Equals(mine.Token, official.Token, StringComparison.Ordinal))
                continue;

            // Tokens differ. The official launcher wrote its own row and keeps it valid, while our
            // copy is a snapshot of a token that rotation may have already killed. Take theirs,
            // unless ours is provably younger — that means we obtained it ourselves after their
            // last write (a login or refresh through this launcher), so theirs is the stale one.
            if (official.TokenExpires < mine.TokenExpires)
            {
                _logger.Debug(
                    "Keeping this launcher's token for {Username}: ours expires {Ours:u}, the official launcher's {Theirs:u}",
                    official.Username, mine.TokenExpires, official.TokenExpires);
                continue;
            }

            await repo.SaveAccountAsync(mine with { Token = official.Token, TokenExpires = official.TokenExpires });
            adopted++;
            adoptedUserIds.Add(official.UserId);
            _logger.Information(
                "Adopted the official launcher's token for {Username} (our stored copy was a stale snapshot, valid until {Expires:u})",
                official.Username, official.TokenExpires);
        }

        if (imported == 0 && adopted == 0)
            _logger.Information("Nothing to import or re-sync: no official launcher storage with readable accounts was found.");

        return new OfficialLauncherSync(imported, adopted, adoptedUserIds);
    }

    /// <summary>What one <see cref="SyncWithOfficialLaunchersAsync"/> pass changed in our store.</summary>
    public sealed record OfficialLauncherSync(int Imported, int Adopted, IReadOnlyList<Guid> AdoptedUserIds)
    {
        public bool Changed => Imported > 0 || Adopted > 0;

        /// <summary>
        /// True when this pass replaced the account's token with the official launcher's copy. Such a
        /// token must not be refreshed straight afterwards: it is live precisely because the official
        /// launcher validated it, and refreshing it would rotate the token out from under the official
        /// launcher and force a re-login there.
        /// </summary>
        public bool WasAdopted(Guid userId) => AdoptedUserIds.Contains(userId);
    }

    private static List<Account> ReadAccountsFromSource(string dirPath)
    {
        if (!Directory.Exists(dirPath))
            return [];

        var accounts = new List<Account>();

        var jsonPath = Path.Combine(dirPath, "accounts.json");
        if (File.Exists(jsonPath))
            accounts.AddRange(ParseAccountsJson(File.ReadAllText(jsonPath)));

        foreach (var dbName in OfficialLauncherStorage.DbFileNames)
        {
            var dbPath = Path.Combine(dirPath, dbName);
            if (File.Exists(dbPath))
                accounts.AddRange(ReadAccountsFromSqlite(dbPath));
        }

        return accounts;
    }

    private static List<Account> ParseAccountsJson(string json)
    {
        var accounts = new List<Account>();

        try
        {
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

    /// <summary>
    /// Reads accounts from an arbitrary launcher database: enumerate its tables, resolve the real
    /// column names through PRAGMA and only then build the SELECT. Every matching table is read —
    /// the official launcher keeps a legacy copy of the same account next to the modern one, and
    /// the legacy token may be the stale one.
    /// </summary>
    private static List<Account> ReadAccountsFromSqlite(string dbPath)
    {
        var accounts = new List<Account>();

        using var conn = OfficialLauncherStorage.OpenReadOnly(dbPath);
        if (conn == null)
            return accounts;

        try
        {
            foreach (var table in OfficialLauncherStorage.ListTables(conn))
            {
                var columns = OfficialLauncherStorage.ListColumns(conn, table);
                if (columns.Count == 0) continue;

                var userIdCol = OfficialLauncherStorage.PickColumn(columns, "userid", "user id", "id", "guid", "accountid");
                var nameCol = OfficialLauncherStorage.PickColumn(columns, "username", "user name", "name", "login", "displayname");
                var tokenCol = OfficialLauncherStorage.PickColumn(columns, "token", "authtoken", "access token", "session");
                var expiryCol = OfficialLauncherStorage.PickColumn(columns,
                    "token expiration", "token expires", "expires", "expiration", "expiry", "valid until");

                if (userIdCol == null || nameCol == null || tokenCol == null)
                    continue;

                var sql = new StringBuilder("SELECT ")
                    .Append(OfficialLauncherStorage.Quote(userIdCol)).Append(", ")
                    .Append(OfficialLauncherStorage.Quote(nameCol)).Append(", ")
                    .Append(OfficialLauncherStorage.Quote(tokenCol));
                if (expiryCol != null) sql.Append(", ").Append(OfficialLauncherStorage.Quote(expiryCol));
                sql.Append(" FROM ").Append(OfficialLauncherStorage.Quote(table));

                _logger.Debug("Reading accounts from {DbPath} with query {Sql}", dbPath, sql.ToString());

                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = sql.ToString();
                    using var reader = cmd.ExecuteReader();

                    var hasExpiry = expiryCol != null;
                    while (reader.Read())
                    {
                        var userId = OfficialLauncherStorage.ParseGuid(reader.GetValue(0));
                        var username = OfficialLauncherStorage.ReadText(reader.GetValue(1));
                        if (userId == null || string.IsNullOrWhiteSpace(username)) continue;

                        var token = OfficialLauncherStorage.ReadText(reader.GetValue(2));
                        // A record without a token cannot authenticate anywhere; importing it
                        // would only produce a profile that silently fails to connect.
                        if (string.IsNullOrWhiteSpace(token)) continue;

                        var expires = hasExpiry && !reader.IsDBNull(3)
                            ? ParseExpiry(reader.GetValue(3))
                            : UnknownExpiry;

                        accounts.Add(new Account(userId.Value, username.Trim(), token!, expires, DateTimeOffset.UtcNow));
                    }
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Query failed on {Table} in {DbPath}", table, dbPath);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to read SQLite accounts from {DbPath}", dbPath);
        }

        return accounts;
    }

    private static DateTimeOffset ParseExpiry(object value) => value switch
    {
        // sqlite-net stores dates as ISO text or as ticks depending on version/config.
        DateTime dt => new DateTimeOffset(
            dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime(),
            TimeSpan.Zero),
        long ticks when ticks > 0 && ticks <= DateTime.MaxValue.Ticks => new DateTimeOffset(
            new DateTime(ticks, DateTimeKind.Unspecified).ToUniversalTime(), TimeSpan.Zero),
        long => UnknownExpiry,
        _ => ParseExpiryText(OfficialLauncherStorage.ReadText(value))
    };

    private static DateTimeOffset ParseExpiryText(string? text)
        => !string.IsNullOrWhiteSpace(text) &&
           DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
               DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : UnknownExpiry;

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
                : UnknownExpiry;

            return new Account(userId, Username, Token ?? "", expires, DateTimeOffset.UtcNow);
        }
    }
}
