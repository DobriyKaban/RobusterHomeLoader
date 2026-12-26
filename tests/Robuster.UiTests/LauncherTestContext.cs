using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Robuster.App.Services;
using Robuster.App.ViewModels;
using Robuster.Core.Auth;
using Robuster.Core.Hub;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;
using Robuster.Engine;
using Robuster.Extensibility;
using Robuster.Modding;

namespace Robuster.UiTests;

internal sealed class LauncherTestContext : IDisposable
{
    public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), $"robuster-ui-{Guid.NewGuid():N}");
    public DatabaseService Database { get; }
    public AccountRepository Accounts { get; }
    public FavoriteRepository Favorites { get; }
    public HttpClient Http { get; }
    public HubApiClient Hub { get; }
    public AuthApiClient Auth { get; }
    public MainWindowViewModel Main { get; }
    public AddonManager Addons { get; }
    public LauncherShell Shell { get; }
    public bool HubUnavailable { get; set; }
    public bool RequireTwoFactor { get; set; }
    public string PacksDirectory => Path.Combine(DirectoryPath, "resourcepacks");
    public string ModsDirectory => Path.Combine(DirectoryPath, "mods");
    private readonly ServiceProvider _services = new ServiceCollection().BuildServiceProvider();

    public LauncherTestContext()
    {
        Directory.CreateDirectory(DirectoryPath);
        Directory.CreateDirectory(PacksDirectory);
        Directory.CreateDirectory(ModsDirectory);
        Database = new DatabaseService(Path.Combine(DirectoryPath, "launcher.db"));
        Database.InitializeAsync().GetAwaiter().GetResult();
        Accounts = new AccountRepository(Database);
        Favorites = new FavoriteRepository(Database);
        Http = new HttpClient(new TestHttpHandler(this));
        Hub = new HubApiClient(Http);
        Auth = new AuthApiClient(Http);
        Addons = new AddonManager(_services, dataDirectory: Path.Combine(DirectoryPath, "addon-data"));
        Shell = new LauncherShell(new ConfigRepository(Database));
        Main = new MainWindowViewModel(Hub, Auth, Accounts, Favorites,
            new HistoryRepository(Database), new CustomServerRepository(Database), new ConfigRepository(Database),
            new ProxySettingsService(new ConfigRepository(Database)),
            new EngineManager(Http), new ContentManager(Http), new GameLauncher(),
            new ModManager(), new ResourcePackManager(), Addons, Shell, initializeState: false);
    }

    public AccountsViewModel CreateAccounts(Action<Account?>? onChanged = null) => new(Auth, Accounts, onChanged ?? (_ => { }));
    public ModsViewModel CreateMods(ConfigRepository? config = null) => new(new ModManager(), ModsDirectory, config);
    public ResourcePacksViewModel CreatePacks() => new(new ResourcePackManager(), PacksDirectory);
    public ModsHubViewModel CreateModsHub() =>
        new(new ModManager(), new ResourcePackManager(), Addons, null, ModsDirectory, PacksDirectory);

    public void AddPack(string id, string name)
    {
        var directory = Path.Combine(PacksDirectory, id);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "meta.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            name, author = "Robuster Community", version = "1.2", description = "Текстуры и звуки для вашей станции."
        }));
        Directory.CreateDirectory(Path.Combine(directory, "Textures"));
        File.WriteAllText(Path.Combine(directory, "Textures", "shared.txt"), id);
    }

    public void Dispose()
    {
        Http.Dispose();
        Database.Dispose();
        _services.Dispose();
        Directory.Delete(DirectoryPath, true);
    }

    private sealed class TestHttpHandler(LauncherTestContext context) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/authenticate", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = JsonContent.Create(new AuthenticateDenyResponse(["Test authentication denied"],
                        context.RequireTwoFactor ? AuthenticateDenyResponseCode.TfaRequired : AuthenticateDenyResponseCode.InvalidCredentials))
                });
            }
            if (path.EndsWith("/api/servers", StringComparison.Ordinal))
            {
                if (context.HubUnavailable) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var names = new[] { "Robuster Home — Основная станция", "Визард — Смена инженеров", "Frontier Station", "Станция дальней связи", "Europa — Research", "Космический форпост", "Delta Station", "Аврора — Для новичков" };
                var entries = names.Select((name, index) => new HubServerEntry(
                    $"ss14://station-{index}.example:1212",
                    new HubServerStatusData(name, 64 - index * 7, 80, [index % 2 == 0 ? "lang:ru" : "lang:en", "rp:med"],
                        DateTimeOffset.UtcNow.AddMinutes(-42).ToString("O"), index % 2 == 0 ? "Barratry" : "Delta", "Secret"), [])).ToList();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(entries) });
            }
            if (path.EndsWith("/api/servers/info", StringComparison.Ordinal) || path.EndsWith("/info", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ServerInfo
                    {
                        Description = "Спокойный сервер со средним уровнем ролевой игры. Сайт: https://wiki.station.example/rules",
                        Links =
                        [
                            new ServerInfoLink("Discord", "discord", "https://discord.gg/station-example"),
                            new ServerInfoLink("GitHub", "github", "https://github.com/station-example/ss14"),
                            new ServerInfoLink("Unsafe", "web", "javascript:alert(1)")
                        ],
                        Build = new ServerBuildInformation("256.0.0", "robuster", "1.0", "https://station.example/client.zip", null, null, null, null, false),
                        Auth = new ServerAuthInformation(AuthMode.Required, null)
                    })
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
