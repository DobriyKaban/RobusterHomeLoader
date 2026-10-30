using Microsoft.Data.Sqlite;

namespace Robuster.Core.Storage;

public record HistoryEntry(string Address, string Name, DateTimeOffset LastConnected);

public class HistoryRepository(DatabaseService db)
{
    private const int MaxEntries = 10;

    public async Task RecordAsync(string address, string name)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var tx = conn.BeginTransaction();

        await using (var upsert = conn.CreateCommand())
        {
            upsert.Transaction = tx;
            upsert.CommandText = """
                INSERT INTO History (Address, Name, LastConnected)
                VALUES (@Address, @Name, @Now)
                ON CONFLICT(Address) DO UPDATE SET Name = excluded.Name, LastConnected = excluded.LastConnected;
                """;
            upsert.Parameters.AddWithValue("@Address", address);
            upsert.Parameters.AddWithValue("@Name", name);
            upsert.Parameters.AddWithValue("@Now", DateTimeOffset.UtcNow.ToString("O"));
            await upsert.ExecuteNonQueryAsync();
        }

        await using (var trim = conn.CreateCommand())
        {
            trim.Transaction = tx;
            trim.CommandText = """
                DELETE FROM History WHERE Address NOT IN (
                    SELECT Address FROM History ORDER BY LastConnected DESC LIMIT @Limit
                );
                """;
            trim.Parameters.AddWithValue("@Limit", MaxEntries);
            await trim.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task<List<HistoryEntry>> GetRecentAsync(int count = MaxEntries)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Address, Name, LastConnected FROM History ORDER BY LastConnected DESC LIMIT @Limit";
        cmd.Parameters.AddWithValue("@Limit", count);

        var list = new List<HistoryEntry>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(new HistoryEntry(reader.GetString(0), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2))));
        return list;
    }

    public async Task RemoveAsync(string address)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM History WHERE Address = @Address";
        cmd.Parameters.AddWithValue("@Address", address);
        await cmd.ExecuteNonQueryAsync();
    }
}
