namespace Robuster.Core.Storage;

public record FavoriteServer(string Address, string Name, DateTimeOffset AddedAt);

public class FavoriteRepository(DatabaseService db)
{
    public Task<List<FavoriteServer>> GetAllFavoritesAsync() =>
        db.QueryAsync(
            "SELECT Address, Name, AddedAt FROM Favorites ORDER BY AddedAt DESC",
            r => new FavoriteServer(r.GetString(0), r.GetString(1), DateTimeOffset.Parse(r.GetString(2))));

    public Task AddFavoriteAsync(string address, string name) =>
        db.ExecuteAsync("""
            INSERT INTO Favorites (Address, Name, AddedAt) VALUES (@Address, @Name, @AddedAt)
            ON CONFLICT(Address) DO UPDATE SET Name = excluded.Name;
            """, ("@Address", address), ("@Name", name), ("@AddedAt", DateTimeOffset.UtcNow.ToString("O")));

    public Task RemoveFavoriteAsync(string address) =>
        db.ExecuteAsync("DELETE FROM Favorites WHERE Address = @Address", ("@Address", address));

    public async Task<bool> IsFavoriteAsync(string address) =>
        await db.ScalarAsync("SELECT 1 FROM Favorites WHERE Address = @Address LIMIT 1", ("@Address", address)) != null;
}
