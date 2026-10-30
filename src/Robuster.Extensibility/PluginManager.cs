using System.Collections.Concurrent;
using System.Reflection;
using Serilog;

namespace Robuster.Extensibility;

public class EventBus : IEventBus
{
    private readonly ConcurrentDictionary<Type, List<Delegate>> _handlers = new();

    public void Subscribe<T>(Action<T> handler)
    {
        _handlers.AddOrUpdate(
            typeof(T),
            _ => [handler],
            (_, list) =>
            {
                lock (list)
                {
                    list.Add(handler);
                }
                return list;
            });
    }

    public void Publish<T>(T eventData)
    {
        if (eventData == null) return;

        if (_handlers.TryGetValue(typeof(T), out var list))
        {
            List<Delegate> copy;
            lock (list)
            {
                copy = [.. list];
            }

            foreach (var del in copy)
            {
                try
                {
                    ((Action<T>)del)(eventData);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Error in EventBus handler for event {EventType}", typeof(T).Name);
                }
            }
        }
    }
}

public class PluginManager
{
    private readonly IServiceProvider _services;
    private readonly EventBus _eventBus;
    private readonly List<ILauncherPlugin> _plugins = [];
    private readonly List<PluginNavigationTab> _navigationTabs = [];
    private readonly ILogger _logger = Log.ForContext<PluginManager>();

    public IReadOnlyList<ILauncherPlugin> Plugins => _plugins;
    public IReadOnlyList<PluginNavigationTab> NavigationTabs => _navigationTabs;
    public IEventBus EventBus => _eventBus;

    public PluginManager(IServiceProvider services, EventBus? eventBus = null)
    {
        _services = services;
        _eventBus = eventBus ?? new EventBus();
    }

    public async Task DiscoverAndLoadPluginsAsync(string pluginsDirectory, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(pluginsDirectory))
        {
            Directory.CreateDirectory(pluginsDirectory);
            return;
        }

        var dllFiles = Directory.GetFiles(pluginsDirectory, "*.dll", SearchOption.AllDirectories);
        foreach (var dll in dllFiles)
        {
            try
            {
                var assembly = Assembly.LoadFrom(dll);
                var pluginTypes = assembly.GetTypes()
                    .Where(t => typeof(ILauncherPlugin).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);

                foreach (var type in pluginTypes)
                {
                    if (Activator.CreateInstance(type) is ILauncherPlugin plugin)
                    {
                        var pluginDataDir = Path.Combine(pluginsDirectory, plugin.Id);
                        Directory.CreateDirectory(pluginDataDir);

                        var context = new PluginContext(_services, _eventBus, pluginDataDir, tab =>
                        {
                            _navigationTabs.Add(tab);
                        });

                        await plugin.InitializeAsync(context, cancellationToken);
                        _plugins.Add(plugin);
                        _logger.Information("Successfully loaded launcher plugin {Name} v{Version}", plugin.Name, plugin.Version);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to load plugin from {DllPath}", dll);
            }
        }
    }

    private sealed class PluginContext : IPluginContext
    {
        private readonly Action<PluginNavigationTab> _onRegisterTab;

        public IServiceProvider Services { get; }
        public IEventBus EventBus { get; }
        public string PluginDataDirectory { get; }

        public PluginContext(
            IServiceProvider services,
            IEventBus eventBus,
            string pluginDataDirectory,
            Action<PluginNavigationTab> onRegisterTab)
        {
            Services = services;
            EventBus = eventBus;
            PluginDataDirectory = pluginDataDirectory;
            _onRegisterTab = onRegisterTab;
        }

        public void RegisterNavigationTab(PluginNavigationTab tab)
        {
            _onRegisterTab(tab);
        }
    }
}
