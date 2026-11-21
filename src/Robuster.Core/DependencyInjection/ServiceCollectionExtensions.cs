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
        services.AddSingleton<ProxySettingsService>();
        services.AddSingleton(sp => LauncherHttp.CreateClient(
            TimeSpan.FromSeconds(30),
            new DynamicWebProxy(sp.GetRequiredService<ProxySettingsService>())));
        services.AddSingleton<AuthApiClient>();
        services.AddSingleton<HubApiClient>();

        return services;
    }
}
