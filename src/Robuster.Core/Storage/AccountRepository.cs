using Microsoft.Data.Sqlite;
using Robuster.Core.Auth;

namespace Robuster.Core.Storage;

public class AccountRepository(DatabaseService db)
{
    private const string AccountColumns = "UserId, Username, Token, TokenExpires, CreatedAt, IsActive, IsGuest, SavedPassword, ModernHwid, LegacyHwid";

    private static Account ReadAccount(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(0)),
        r.GetString(1),
        r.GetString(2),
        DateTimeOffset.Parse(r.GetString(3)),
        DateTimeOffset.Parse(r.GetString(4)),
        r.GetInt32(5) == 1,
        r.GetInt32(6) == 1,
        r.IsDBNull(7) ? null : r.GetString(7),
        null,
        r.IsDBNull(8) ? null : r.GetString(8),
        r.IsDBNull(9) ? null : r.GetString(9)
    );

    public Task<List<Account>> GetAllAccountsAsync() =>
        db.QueryAsync($"SELECT {AccountColumns} FROM Accounts ORDER BY CreatedAt DESC", ReadAccount);

    public async Task<Account?> GetActiveAccountAsync() =>
        (await db.QueryAsync($"SELECT {AccountColumns} FROM Accounts WHERE IsActive = 1 LIMIT 1", ReadAccount)).FirstOrDefault();

    public async Task<int> GetAccountNumberAsync(Guid userId)
    {
        var ordered = (await GetAllAccountsAsync()).OrderBy(a => a.CreatedAt).ToList();
        var index = ordered.FindIndex(a => a.UserId == userId);
        return index < 0 ? 0 : index + 1;
    }

    public Task SetActiveAccountAsync(Guid userId) =>
        db.ExecuteAsync("UPDATE Accounts SET IsActive = CASE WHEN UserId = @UserId THEN 1 ELSE 0 END", ("@UserId", userId.ToString()));

    public async Task SaveAccountAsync(Account account)
    {
        await db.ExecuteAsync("""
            INSERT INTO Accounts (UserId, Username, Token, TokenExpires, CreatedAt, IsActive, IsGuest, SavedPassword, ModernHwid, LegacyHwid)
            VALUES (@UserId, @Username, @Token, @TokenExpires, @CreatedAt, @IsActive, @IsGuest, @SavedPassword, @ModernHwid, @LegacyHwid)
            ON CONFLICT(UserId) DO UPDATE SET
                Username = excluded.Username,
                Token = excluded.Token,
                TokenExpires = excluded.TokenExpires,
                IsActive = excluded.IsActive,
                IsGuest = excluded.IsGuest,
                SavedPassword = excluded.SavedPassword,
                ModernHwid = COALESCE(excluded.ModernHwid, Accounts.ModernHwid),
                LegacyHwid = COALESCE(excluded.LegacyHwid, Accounts.LegacyHwid);
            """,
            ("@UserId", account.UserId.ToString()),
            ("@Username", account.Username),
            ("@Token", account.Token),
            ("@TokenExpires", account.TokenExpires.ToString("O")),
            ("@CreatedAt", account.CreatedAt.ToString("O")),
            ("@IsActive", account.IsActive ? 1 : 0),
            ("@IsGuest", account.IsGuest ? 1 : 0),
            ("@SavedPassword", (object?)account.SavedPassword ?? DBNull.Value),
            ("@ModernHwid", (object?)account.ModernHwid ?? DBNull.Value),
            ("@LegacyHwid", (object?)account.LegacyHwid ?? DBNull.Value));

        if (account.IsActive) await SetActiveAccountAsync(account.UserId);
    }

    public Task UpdateAccountHwidsAsync(Guid userId, string modernHwid, string legacyHwid) =>
        db.ExecuteAsync(
            "UPDATE Accounts SET ModernHwid = @ModernHwid, LegacyHwid = @LegacyHwid WHERE UserId = @UserId",
            ("@UserId", userId.ToString()),
            ("@ModernHwid", modernHwid),
            ("@LegacyHwid", legacyHwid));

    public Task DeleteAccountAsync(Guid userId) =>
        db.ExecuteAsync("DELETE FROM Accounts WHERE UserId = @UserId", ("@UserId", userId.ToString()));
}
