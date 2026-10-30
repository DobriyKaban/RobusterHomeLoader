using Microsoft.Data.Sqlite;

namespace Robuster.Core.Storage;

public record FavoriteServer(string Address, string Name, DateTimeOffset AddedAt);

public class FavoriteRepository(DatabaseService db)
{
    public async Task<List<FavoriteServer>> GetAllFavoritesAsync()
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Address, Name, AddedAt FROM Favorites ORDER BY AddedAt DESC";

        var list = new List<FavoriteServer>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(new FavoriteServer(reader.GetString(0), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2))));

        return list;
    }

    public async Task AddFavoriteAsync(string address, string name)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Favorites (Address, Name, AddedAt)
            VALUES (@Address, @Name, @AddedAt)
            ON CONFLICT(Address) DO UPDATE SET Name = excluded.Name;
            """;
        cmd.Parameters.AddWithValue("@Address", address);
        cmd.Parameters.AddWithValue("@Name", name);
        cmd.Parameters.AddWithValue("@AddedAt", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task RemoveFavoriteAsync(string address)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Favorites WHERE Address = @Address";
        cmd.Parameters.AddWithValue("@Address", address);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<bool> IsFavoriteAsync(string address)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM Favorites WHERE Address = @Address LIMIT 1";
        cmd.Parameters.AddWithValue("@Address", address);
        return await cmd.ExecuteScalarAsync() != null;
    }
}
