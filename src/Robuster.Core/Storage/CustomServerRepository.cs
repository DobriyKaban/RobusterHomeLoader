namespace Robuster.Core.Storage;

public record CustomServer(int Id, string Name, string Address, DateTimeOffset AddedAt);

public class CustomServerRepository(DatabaseService db)
{
    public Task<List<CustomServer>> GetAllAsync() =>
        db.QueryAsync(
            "SELECT Id, Name, Address, AddedAt FROM CustomServers ORDER BY AddedAt DESC",
            r => new CustomServer(r.GetInt32(0), r.GetString(1), r.GetString(2), DateTimeOffset.Parse(r.GetString(3))));

    public Task AddAsync(string name, string address) =>
        db.ExecuteAsync("""
            INSERT INTO CustomServers (Name, Address, AddedAt) VALUES (@Name, @Address, @AddedAt)
            ON CONFLICT(Address) DO UPDATE SET Name = excluded.Name;
            """, ("@Name", name), ("@Address", address), ("@AddedAt", DateTimeOffset.UtcNow.ToString("O")));

    public Task RemoveAsync(string address) =>
        db.ExecuteAsync("DELETE FROM CustomServers WHERE Address = @Address", ("@Address", address));
}
