using Microsoft.Data.Sqlite;

namespace Robuster.Core.Storage;

public record CustomServer(int Id, string Name, string Address, DateTimeOffset AddedAt);

public class CustomServerRepository(DatabaseService db)
{
    public async Task<List<CustomServer>> GetAllAsync()
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, Address, AddedAt FROM CustomServers ORDER BY AddedAt DESC";

        var list = new List<CustomServer>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(new CustomServer(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), DateTimeOffset.Parse(reader.GetString(3))));
        return list;
    }

    public async Task AddAsync(string name, string address)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO CustomServers (Name, Address, AddedAt)
            VALUES (@Name, @Address, @AddedAt)
            ON CONFLICT(Address) DO UPDATE SET Name = excluded.Name;
            """;
        cmd.Parameters.AddWithValue("@Name", name);
        cmd.Parameters.AddWithValue("@Address", address);
        cmd.Parameters.AddWithValue("@AddedAt", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task RemoveAsync(string address)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM CustomServers WHERE Address = @Address";
        cmd.Parameters.AddWithValue("@Address", address);
        await cmd.ExecuteNonQueryAsync();
    }
}
