using Robuster.Core.Auth;
using Robuster.Core.Storage;
using Xunit;

namespace Robuster.Tests;

public class DatabaseTests : IDisposable
{
    private readonly string _tempDbPath;
    private readonly DatabaseService _db;

    public DatabaseTests()
    {
        _tempDbPath = Path.Combine(Path.GetTempPath(), $"robuster_test_{Guid.NewGuid():N}.db");
        _db = new DatabaseService(_tempDbPath);
        _db.InitializeAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task Can_Save_And_Retrieve_Account()
    {
        var repo = new AccountRepository(_db);
        var userId = Guid.NewGuid();
        var account = new Account(
            UserId: userId,
            Username: "TestAstronaut",
            Token: "secret_token_123",
            TokenExpires: DateTimeOffset.UtcNow.AddDays(7),
            CreatedAt: DateTimeOffset.UtcNow,
            IsActive: true
        );

        await repo.SaveAccountAsync(account);

        var active = await repo.GetActiveAccountAsync();
        Assert.NotNull(active);
        Assert.Equal(userId, active.UserId);
        Assert.Equal("TestAstronaut", active.Username);
        Assert.Equal("secret_token_123", active.Token);
    }

    [Fact]
    public async Task Can_Store_And_Read_Config_Values()
    {
        var repo = new ConfigRepository(_db);

        await repo.SetValueAsync("CustomHubUrl", "https://custom.hub.com");
        var val = await repo.GetValueAsync("CustomHubUrl");
        Assert.Equal("https://custom.hub.com", val);

        await repo.SetValueAsync("AutoLogin", true);
        var autoLogin = await repo.GetValueAsync("AutoLogin", false);
        Assert.True(autoLogin);
    }

    public void Dispose()
    {
        _db.Dispose();
        if (File.Exists(_tempDbPath))
        {
            try { File.Delete(_tempDbPath); } catch { }
        }
    }
}
