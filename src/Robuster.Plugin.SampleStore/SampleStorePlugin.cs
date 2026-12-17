using Robuster.Extensibility;

namespace Robuster.Plugin.SampleStore;

public class SampleStorePlugin : ILauncherAddon
{
    private int _launchesObserved;

    public string Id => "robuster.plugin.store";
    public string Name => "Robuster Community Store";
    public string Version => "1.1.0";
    public string Author => "Robuster Team";
    public string Description => "Demonstration catalog: navigation tab, theme, command and launch interceptor.";

    public Task InitializeAsync(IAddonContext context, CancellationToken cancellationToken = default)
    {
        context.RegisterNavigationTab(new AddonNavigationTab(
            Id: "store",
            Title: "Каталог сообщества",
            IconName: "layers",
            ViewFactory: () => new StoreView(),
            Order: 20
        ));

        context.RegisterTheme(new ThemeContribution(
            Id: "store.violet",
            Name: "Store Violet",
            AccentHex: "#9A6BE0",
            BackgroundHex: "#0B0A12",
            SoulTintHex: "#C9A8F5"
        ));

        context.RegisterCommandPaletteEntry(new AddonCommand(
            Id: "store.show-launches",
            Title: "Сколько запусков видел каталог",
            Description: "Показывает, сколько запусков прошло через перехватчик дополнения.",
            Execute: () =>
            {
                Console.WriteLine($"[store] launches observed: {_launchesObserved}");
                return Task.CompletedTask;
            }
        ));

        context.RegisterLaunchInterceptor(request =>
        {
            _launchesObserved++;
            request.Environment["ROBUSTER_STORE_SERVER"] = request.ServerAddress;
            request.Environment["ROBUSTER_STORE_ENGINE"] = request.EngineVersion;
            return Task.FromResult(LaunchResult.Continue);
        });

        return Task.CompletedTask;
    }

    public Task ShutdownAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
