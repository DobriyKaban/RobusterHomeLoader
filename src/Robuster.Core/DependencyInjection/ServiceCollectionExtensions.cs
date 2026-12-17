using Microsoft.Extensions.DependencyInjection;
using Robuster.Core.Auth;
using Robuster.Core.Hub;
using Robuster.Core.Paths;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;

namespace Robuster.Core.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRobusterCore(this IServiceCollection services, string? customDataDir = null)
    {
        LauncherPaths.EnsureDirectories();

        services.AddSingleton<DatabaseService>(_ =>
        {
            var dbPath = customDataDir != null ? Path.Combine(customDataDir, "launcher.db") : LauncherPaths.PathLauncherDb;
            var db = new DatabaseService(dbPath);
            db.InitializeAsync().GetAwaiter().GetResult();
            return db;
        });

        services.AddSingleton<AccountRepository>();
        services.AddSingleton<ConfigRepository>();
        services.AddSingleton<FavoriteRepository>();
        services.AddSingleton<HistoryRepository>();
        services.AddSingleton<CustomServerRepository>();
        services.AddSingleton<ServerHealthRepository>();
        services.AddSingleton<ProxySettingsService>();
        // Loopback CONNECT->SOCKS5 bridge: the game client cannot consume a socks5:// URL, so it
        // gets this instead. Started lazily, only when a SOCKS5 profile is actually enabled.
        services.AddSingleton<Socks5HttpBridge>();
        services.AddSingleton(sp =>
        {
            var proxySettings = sp.GetRequiredService<ProxySettingsService>();
            // The HTTP proxy goes through IWebProxy; SOCKS5 is tunnelled per connection inside the
            // handler, so both are handed over and resolved on every attempt.
            return LauncherHttp.CreateClient(
                TimeSpan.FromSeconds(30),
                new DynamicWebProxy(proxySettings),
                () => proxySettings.CurrentSocks5);
        });
        services.AddSingleton<AuthApiClient>();
        services.AddSingleton<HubApiClient>();

        return services;
    }
}
