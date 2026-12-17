using Microsoft.Extensions.DependencyInjection;
using Robuster.Extensibility;
using Robuster.Plugin.SampleStore;
using Xunit;

namespace Robuster.Tests;

public class AddonTests
{
    [Fact]
    public async Task Can_Initialize_Addon_And_Register_Tab()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var addonManager = new AddonManager(services);

        var addon = new SampleStorePlugin();
        AddonNavigationTab? registered = null;
        var context = new TestAddonContext(services, addonManager.EventBus, "test_dir", tab => registered = tab);

        await addon.InitializeAsync(context);

        Assert.NotNull(registered);
        Assert.Equal("store", registered.Id);
        Assert.Equal("Каталог сообщества", registered.Title);
        Assert.Equal("layers", registered.IconName);
    }

    [Fact]
    public void EventBus_Publishes_And_Receives_Events()
    {
        var eventBus = new EventBus();
        GameStartingEvent? received = null;
        eventBus.Subscribe<GameStartingEvent>(e => received = e);

        eventBus.Publish(new GameStartingEvent("ss14://127.0.0.1:1212", "150.0.0", "station14"));

        Assert.NotNull(received);
        Assert.Equal("ss14://127.0.0.1:1212", received.ServerAddress);
    }

    [Fact]
    public async Task Launch_Interceptor_Can_Cancel_And_Modify_Environment()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var addonManager = new AddonManager(services);

        addonManager.AddLaunchInterceptor(request =>
        {
            request.Environment["EXTRA_FLAG"] = "1";
            return Task.FromResult(LaunchResult.Continue);
        });
        addonManager.AddLaunchInterceptor(_ => Task.FromResult(LaunchResult.Cancel("blocked by addon")));

        var request = new LaunchRequest { ServerAddress = "ss14://localhost:1212", EngineVersion = "150.0.0" };
        var result = await addonManager.RunLaunchInterceptorsAsync(request);

        Assert.False(result.Proceed);
        Assert.Equal("blocked by addon", result.CancelReason);
        Assert.Equal("1", request.Environment["EXTRA_FLAG"]);
    }

    [Fact]
    public void Scoped_Subscription_Stops_After_Dispose()
    {
        var eventBus = new EventBus();
        var count = 0;
        var sub = eventBus.SubscribeScoped<GameExitedEvent>(_ => count++);

        eventBus.Publish(new GameExitedEvent(0));
        sub.Dispose();
        eventBus.Publish(new GameExitedEvent(0));

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Disabling_Addon_Withdraws_Contributions_And_Enabling_Restores_Them()
    {
        await WithAddonDirectory(async directory =>
        {
            var manager = new AddonManager(new ServiceCollection().BuildServiceProvider());

            await manager.DiscoverAndLoadAddonsAsync(directory);

            var state = Assert.Single(manager.States);
            Assert.Equal("robuster.plugin.store", state.Id);
            Assert.True(state.IsEnabled);
            Assert.True(state.IsInitialized);
            Assert.Single(manager.NavigationTabs);
            Assert.Single(manager.Themes);
            Assert.Single(manager.Commands);
            var original = Assert.Single(manager.Addons);

            await manager.SetEnabledAsync(state.Id, false);

            state = Assert.Single(manager.States);
            Assert.False(state.IsEnabled);
            Assert.False(state.IsInitialized);
            Assert.Empty(manager.Addons);
            Assert.Empty(manager.NavigationTabs);
            Assert.Empty(manager.Themes);
            Assert.Empty(manager.Commands);
            Assert.Equal(1, state.TabCount);

            await manager.SetEnabledAsync(state.Id, true);

            state = Assert.Single(manager.States);
            Assert.True(state.IsInitialized);
            Assert.Null(state.LoadError);
            Assert.NotSame(original, Assert.Single(manager.Addons));
            Assert.Single(manager.NavigationTabs);
            Assert.Single(manager.Themes);
            Assert.Single(manager.Commands);
        });
    }

    [Fact]
    public async Task Disabled_State_Survives_A_New_Manager_Instance()
    {
        await WithAddonDirectory(async directory =>
        {
            var store = new MemoryStateStore();
            var first = new AddonManager(new ServiceCollection().BuildServiceProvider(), stateStore: store);
            await first.DiscoverAndLoadAddonsAsync(directory);
            await first.SetEnabledAsync("robuster.plugin.store", false);
            Assert.Equal(["robuster.plugin.store"], store.Disabled);

            var second = new AddonManager(new ServiceCollection().BuildServiceProvider(), stateStore: store);
            await second.DiscoverAndLoadAddonsAsync(directory);

            var state = Assert.Single(second.States);
            Assert.False(state.IsEnabled);
            Assert.False(state.IsInitialized);
            Assert.Empty(second.NavigationTabs);
        });
    }

    [Fact]
    public async Task Scan_Ignores_Dlls_That_Do_Not_Use_The_Addon_Contract()
    {
        await WithAddonDirectory(async directory =>
        {
            File.Copy(typeof(Robuster.Core.Paths.LauncherPaths).Assembly.Location, Path.Combine(directory, "Robuster.Core.dll"));
            await File.WriteAllTextAsync(Path.Combine(directory, "junk.dll"), "not an assembly");

            var manager = new AddonManager(new ServiceCollection().BuildServiceProvider());
            await manager.DiscoverAndLoadAddonsAsync(directory);

            Assert.Equal("robuster.plugin.store", Assert.Single(manager.States).Id);
            Assert.Empty(manager.LoadFailures);
        });
    }

    private static async Task WithAddonDirectory(Func<string, Task> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-addons-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            File.Copy(typeof(SampleStorePlugin).Assembly.Location, Path.Combine(directory, "Robuster.Plugin.SampleStore.dll"));
            await body(directory);
        }
        finally
        {
            try { Directory.Delete(directory, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class MemoryStateStore : IAddonStateStore
    {
        public List<string> Disabled { get; } = [];

        public IReadOnlyCollection<string> LoadDisabled() => Disabled;

        public void SaveDisabled(IEnumerable<string> ids)
        {
            Disabled.Clear();
            Disabled.AddRange(ids);
        }
    }

    private sealed class TestAddonContext : IAddonContext
    {
        private readonly Action<AddonNavigationTab> _onTab;

        public IServiceProvider Services { get; }
        public IEventBus EventBus { get; }
        public string AddonDataDirectory { get; }
        public ILauncherShell Shell { get; }

        public TestAddonContext(IServiceProvider services, IEventBus eventBus, string dir, Action<AddonNavigationTab> onTab,
            ILauncherShell? shell = null)
        {
            Services = services;
            EventBus = eventBus;
            AddonDataDirectory = dir;
            Shell = shell ?? new DetachedShell();
            _onTab = onTab;
        }

        public void RegisterNavigationTab(AddonNavigationTab tab) => _onTab(tab);
        public void DecorateNavigationTab(string tabId, Func<object, object> decorator) { }
        public void RegisterTheme(ThemeContribution theme) { }
        public void RegisterSettingsSection(AddonSettingsSection section) { }
        public void RegisterCommandPaletteEntry(AddonCommand command) { }
        public void RegisterLaunchInterceptor(Func<LaunchRequest, Task<LaunchResult>> interceptor) { }
        public IDisposable RegisterHook<T>(Action<T> handler) where T : class => EventBus.SubscribeScoped(handler);
    }

    private sealed class DetachedShell : ILauncherShell
    {
        public NavPanelPosition Position { get; set; } = NavPanelPosition.Bottom;
        public IReadOnlyList<string> TabOrder { get; private set; } = [];
        public void MoveTab(string tabId, int newIndex) { }
        public event Action? LayoutChanged { add { } remove { } }
    }
}
