using Microsoft.Extensions.DependencyInjection;
using Robuster.Extensibility;
using Robuster.Plugin.SampleStore;
using Xunit;

namespace Robuster.Tests;

public class PluginTests
{
    [Fact]
    public async Task Can_Initialize_Plugin_And_Register_Tab()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var pluginManager = new PluginManager(services);

        var plugin = new SampleStorePlugin();
        var context = new TestPluginContext(services, pluginManager.EventBus, "test_dir", tab =>
        {
            Assert.Equal("store", tab.Id);
            Assert.Equal("Каталог сообщества", tab.Title);
            Assert.Equal("layers", tab.IconName);
        });

        await plugin.InitializeAsync(context);
    }

    [Fact]
    public void EventBus_Publishes_And_Receives_Events()
    {
        var eventBus = new EventBus();
        GameStartingEvent? receivedEvent = null;

        eventBus.Subscribe<GameStartingEvent>(e =>
        {
            receivedEvent = e;
        });

        eventBus.Publish(new GameStartingEvent("ss14://127.0.0.1:1212", "150.0.0", "station14"));

        Assert.NotNull(receivedEvent);
        Assert.Equal("ss14://127.0.0.1:1212", receivedEvent.ServerAddress);
        Assert.Equal("150.0.0", receivedEvent.EngineVersion);
    }

    private sealed class TestPluginContext : IPluginContext
    {
        private readonly Action<PluginNavigationTab> _onTab;

        public IServiceProvider Services { get; }
        public IEventBus EventBus { get; }
        public string PluginDataDirectory { get; }

        public TestPluginContext(IServiceProvider services, IEventBus eventBus, string dir, Action<PluginNavigationTab> onTab)
        {
            Services = services;
            EventBus = eventBus;
            PluginDataDirectory = dir;
            _onTab = onTab;
        }

        public void RegisterNavigationTab(PluginNavigationTab tab)
        {
            _onTab(tab);
        }
    }
}
