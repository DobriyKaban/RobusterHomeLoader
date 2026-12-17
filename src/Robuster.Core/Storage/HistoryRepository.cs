namespace Robuster.Core.Storage;

public record HistoryEntry(string Address, string Name, DateTimeOffset LastConnected);

public class HistoryRepository(DatabaseService db)
{
    private const int MaxEntries = 10;

    public Task RecordAsync(string address, string name) =>
        db.TransactionAsync(
            ("""
             INSERT INTO History (Address, Name, LastConnected)
             VALUES (@Address, @Name, @Now)
             ON CONFLICT(Address) DO UPDATE SET Name = excluded.Name, LastConnected = excluded.LastConnected;
             """,
             [("@Address", address), ("@Name", name), ("@Now", DateTimeOffset.UtcNow.ToString("O"))]),
            ("""
             DELETE FROM History WHERE Address NOT IN (
                 SELECT Address FROM History ORDER BY LastConnected DESC LIMIT @Limit
             );
             """,
             [("@Limit", MaxEntries)]));

    public Task<List<HistoryEntry>> GetRecentAsync(int count = MaxEntries) =>
        db.QueryAsync(
            "SELECT Address, Name, LastConnected FROM History ORDER BY LastConnected DESC LIMIT @Limit",
            r => new HistoryEntry(r.GetString(0), r.GetString(1), DateTimeOffset.Parse(r.GetString(2))),
            ("@Limit", count));

    public Task RemoveAsync(string address) =>
        db.ExecuteAsync("DELETE FROM History WHERE Address = @Address", ("@Address", address));
}
