namespace Robuster.Core.Storage;

public class ConfigRepository(DatabaseService db)
{
    public async Task<string?> GetValueAsync(string key)
    {
        var value = await db.ScalarAsync("SELECT Value FROM Config WHERE Key = @Key LIMIT 1", ("@Key", key));
        return value?.ToString();
    }

    public async Task<T> GetValueAsync<T>(string key, T defaultValue)
    {
        var val = await GetValueAsync(key);
        if (string.IsNullOrEmpty(val)) return defaultValue;
        try { return (T)Convert.ChangeType(val, typeof(T)); }
        catch { return defaultValue; }
    }

    public Task SetValueAsync(string key, string? value) => value == null
        ? db.ExecuteAsync("DELETE FROM Config WHERE Key = @Key", ("@Key", key))
        : db.ExecuteAsync("""
            INSERT INTO Config (Key, Value) VALUES (@Key, @Value)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
            """, ("@Key", key), ("@Value", value));

    public async Task SetValueAsync<T>(string key, T value) => await SetValueAsync(key, value?.ToString());
}