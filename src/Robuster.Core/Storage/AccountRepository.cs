using Microsoft.Data.Sqlite;
using Robuster.Core.Auth;

namespace Robuster.Core.Storage;

public class AccountRepository(DatabaseService db)
{
    private const string AccountColumns = "UserId, Username, Token, TokenExpires, CreatedAt, IsActive, IsGuest, SavedPassword";

    public async Task<List<Account>> GetAllAccountsAsync()
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {AccountColumns} FROM Accounts ORDER BY CreatedAt DESC";

        var list = new List<Account>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(ReadAccount(reader));

        return list;
    }

    public async Task<Account?> GetActiveAccountAsync()
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {AccountColumns} FROM Accounts WHERE IsActive = 1 LIMIT 1";

        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadAccount(reader) : null;
    }

    /// <summary>
    /// 1-based position of the account in connection order (earliest CreatedAt = 1).
    /// Returns 0 when the account is not found.
    /// </summary>
    public async Task<int> GetAccountNumberAsync(Guid userId)
    {
        var accounts = await GetAllAccountsAsync();
        var index = accounts
            .OrderBy(a => a.CreatedAt)
            .Select((a, i) => (a.UserId, Number: i + 1))
            .FirstOrDefault(entry => entry.UserId == userId);
        return accounts.Any(a => a.UserId == userId) ? index.Number : 0;
    }

    public async Task SetActiveAccountAsync(Guid userId)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Accounts SET IsActive = CASE WHEN UserId = @UserId THEN 1 ELSE 0 END";
        cmd.Parameters.AddWithValue("@UserId", userId.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task SaveAccountAsync(Account account)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Accounts (UserId, Username, Token, TokenExpires, CreatedAt, IsActive, IsGuest, SavedPassword)
            VALUES (@UserId, @Username, @Token, @TokenExpires, @CreatedAt, @IsActive, @IsGuest, @SavedPassword)
            ON CONFLICT(UserId) DO UPDATE SET
                Username = excluded.Username,
                Token = excluded.Token,
                TokenExpires = excluded.TokenExpires,
                IsActive = excluded.IsActive,
                IsGuest = excluded.IsGuest,
                SavedPassword = excluded.SavedPassword;
            """;

        cmd.Parameters.AddWithValue("@UserId", account.UserId.ToString());
        cmd.Parameters.AddWithValue("@Username", account.Username);
        cmd.Parameters.AddWithValue("@Token", account.Token);
        cmd.Parameters.AddWithValue("@TokenExpires", account.TokenExpires.ToString("O"));
        cmd.Parameters.AddWithValue("@CreatedAt", account.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("@IsActive", account.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("@IsGuest", account.IsGuest ? 1 : 0);
        cmd.Parameters.AddWithValue("@SavedPassword", (object?)account.SavedPassword ?? DBNull.Value);

        await cmd.ExecuteNonQueryAsync();

        if (account.IsActive)
            await SetActiveAccountAsync(account.UserId);
    }

    public async Task DeleteAccountAsync(Guid userId)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Accounts WHERE UserId = @UserId";
        cmd.Parameters.AddWithValue("@UserId", userId.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    private static Account ReadAccount(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)),
        reader.GetString(1),
        reader.GetString(2),
        DateTimeOffset.Parse(reader.GetString(3)),
        DateTimeOffset.Parse(reader.GetString(4)),
        reader.GetInt32(5) == 1,
        reader.GetInt32(6) == 1,
        reader.IsDBNull(7) ? null : reader.GetString(7)
    );
}
