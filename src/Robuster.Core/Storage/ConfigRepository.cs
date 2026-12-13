using Microsoft.Data.Sqlite;

namespace Robuster.Core.Storage;

public class ConfigRepository(DatabaseService db)
{
    public async Task<string?> GetValueAsync(string key)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Value FROM Config WHERE Key = @Key LIMIT 1";
        cmd.Parameters.AddWithValue("@Key", key);
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }

    public async Task<T> GetValueAsync<T>(string key, T defaultValue)
    {
        var val = await GetValueAsync(key);
        if (string.IsNullOrEmpty(val)) return defaultValue;
        try { return (T)Convert.ChangeType(val, typeof(T)); }
        catch { return defaultValue; }
    }

    public async Task SetValueAsync(string key, string? value)
    {
        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = value == null
            ? "DELETE FROM Config WHERE Key = @Key"
            : """
              INSERT INTO Config (Key, Value)
              VALUES (@Key, @Value)
              ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
              """;
        cmd.Parameters.AddWithValue("@Key", key);
        if (value != null) cmd.Parameters.AddWithValue("@Value", value);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task SetValueAsync<T>(string key, T value) => await SetValueAsync(key, value?.ToString());
}