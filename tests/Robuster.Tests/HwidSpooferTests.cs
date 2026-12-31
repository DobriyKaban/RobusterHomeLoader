using Robuster.Core.Auth;
using Robuster.Core.Storage;
using Robuster.Engine;
using Xunit;

namespace Robuster.Tests;

public class HwidSpooferTests
{
    [Theory]
    [InlineData("", true)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", true)]
    [InlineData("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", true)]
    [InlineData("1234", false)]
    [InlineData("ZZZZ456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", false)]
    public void IsValidHex_Validates_Format(string input, bool expected)
    {
        Assert.Equal(expected, HwidSpooferOptions.IsValidHex(input));
    }

    [Fact]
    public void GenerateRandomHex_Returns_64_Valid_Uppercase_Chars()
    {
        var first = HwidSpooferOptions.GenerateRandomHex();
        var second = HwidSpooferOptions.GenerateRandomHex();

        Assert.Equal(64, first.Length);
        Assert.True(HwidSpooferOptions.IsValidHex(first));
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task Options_RoundTrip_In_ConfigRepository()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"robuster_hwid_cfg_{Guid.NewGuid():N}.db");
        try
        {
            using var db = new DatabaseService(dbPath);
            await db.InitializeAsync();
            var config = new ConfigRepository(db);

            var modern = HwidSpooferOptions.GenerateRandomHex();
            var legacy = HwidSpooferOptions.GenerateRandomHex();
            await HwidSpooferOptions.SaveAsync(config, new HwidSpooferOptions(true, true, modern, legacy, true));

            var loaded = await HwidSpooferOptions.LoadAsync(config);
            Assert.True(loaded.Enabled);
            Assert.True(loaded.BindToAccount);
            Assert.True(loaded.DisallowAuthHwid);
            Assert.Equal(modern, loaded.ForcedModernHwid);
            Assert.Equal(legacy, loaded.ForcedLegacyHwid);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task AccountRepository_Persists_And_Preserves_Bound_Hwids()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"robuster_hwid_acc_{Guid.NewGuid():N}.db");
        try
        {
            using var db = new DatabaseService(dbPath);
            await db.InitializeAsync();
            var repo = new AccountRepository(db);

            var userId = Guid.NewGuid();
            var account = new Account(userId, "Tester", "tok1", DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow, IsActive: true);
            await repo.SaveAccountAsync(account);

            var modern = HwidSpooferOptions.GenerateRandomHex();
            var legacy = HwidSpooferOptions.GenerateRandomHex();
            await repo.UpdateAccountHwidsAsync(userId, modern, legacy);

            var refreshed = account with { Token = "tok2" };
            await repo.SaveAccountAsync(refreshed);

            var loaded = await repo.GetActiveAccountAsync();
            Assert.NotNull(loaded);
            Assert.Equal("tok2", loaded.Token);
            Assert.Equal(modern, loaded.ModernHwid);
            Assert.Equal(legacy, loaded.LegacyHwid);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public void LaunchManifest_Includes_Hwid_When_Enabled_Without_Mods()
    {
        var hwid = new RobusterLaunchHwidConfig(true, HwidSpooferOptions.GenerateRandomHex(), HwidSpooferOptions.GenerateRandomHex(), Guid.NewGuid().ToString());
        var config = LaunchManifest.FromSelection([], [], null, hwid);

        Assert.NotNull(config.Hwid);
        Assert.True(config.Hwid.Enabled);
        var path = LaunchManifest.WriteIfNeeded(config);
        Assert.NotNull(path);
        var json = File.ReadAllText(path);
        Assert.Contains("\"hwid\"", json);
        Assert.Contains(hwid.ModernHwid, json);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
        try { if (File.Exists(path + "-wal")) File.Delete(path + "-wal"); } catch { }
        try { if (File.Exists(path + "-shm")) File.Delete(path + "-shm"); } catch { }
    }
}

