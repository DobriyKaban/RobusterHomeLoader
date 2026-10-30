using Robuster.Extensibility;

namespace Robuster.Plugin.SampleStore;

public class SampleStorePlugin : ILauncherPlugin
{
    public string Id => "robuster.plugin.store";
    public string Name => "Robuster Community Store";
    public string Version => "1.0.0";
    public string Author => "Robuster Team";
    public string Description => "Demonstration catalog for community resource packs and Harmony mods.";

    public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        context.RegisterNavigationTab(new PluginNavigationTab(
            Id: "store",
            Title: "Каталог сообщества",
            IconName: "layers",
            ViewFactory: () => new StoreView(),
            Order: 20
        ));
        return Task.CompletedTask;
    }

    public Task ShutdownAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
