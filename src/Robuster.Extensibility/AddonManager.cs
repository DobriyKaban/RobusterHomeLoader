using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Serilog;

namespace Robuster.Extensibility;

public sealed class AddonManager
{
    public sealed record ContributionCounts(int Tabs, int Themes, int Sections, int Commands, int Interceptors, bool DecoratesPages);

    private sealed class ContributionBucket
    {
        public List<AddonNavigationTab> Tabs { get; } = [];
        public List<ThemeContribution> Themes { get; } = [];
        public List<AddonSettingsSection> Sections { get; } = [];
        public List<AddonCommand> Commands { get; } = [];
        public List<Func<LaunchRequest, Task<LaunchResult>>> Interceptors { get; } = [];
        public Dictionary<string, Func<object, object>> Decorators { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<IDisposable> Hooks { get; } = [];

        public ContributionCounts Counts =>
            new(Tabs.Count, Themes.Count, Sections.Count, Commands.Count, Interceptors.Count, Decorators.Count > 0);

        public void Clear()
        {
            Tabs.Clear();
            Themes.Clear();
            Sections.Clear();
            Commands.Clear();
            Interceptors.Clear();
            Decorators.Clear();
            foreach (var hook in Hooks)
            {
                try { hook.Dispose(); }
                catch { }
            }
            Hooks.Clear();
        }
    }

    private sealed class AddonEntry
    {
        public required Type AddonType { get; init; }
        public required string DllPath { get; init; }
        public required ILauncherAddon Addon { get; set; }
        public bool IsInitialized { get; set; }
        public string? LoadError { get; set; }
        public ContributionBucket Bucket { get; } = new();
        public ContributionCounts LastCounts { get; set; } = new(0, 0, 0, 0, 0, false);
    }

    private readonly IServiceProvider _services;
    private readonly EventBus _eventBus;
    private readonly ILauncherShell? _shell;
    private readonly IAddonStateStore? _stateStore;
    private readonly string _dataDirectory;
    private readonly ContributionBucket _host = new();
    private readonly List<AddonEntry> _entries = [];
    private readonly HashSet<string> _disabled;
    private readonly HashSet<string> _scannedDlls = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _loadFailures = [];
    private readonly ILogger _logger = Log.ForContext<AddonManager>();
    private string _addonsDirectory = string.Empty;

    public event Action? Changed;

    public AddonManager(IServiceProvider services, EventBus? eventBus = null, ILauncherShell? shell = null,
        IAddonStateStore? stateStore = null, string? dataDirectory = null)
    {
        _services = services;
        _eventBus = eventBus ?? new EventBus();
        _shell = shell;
        _stateStore = stateStore;
        _dataDirectory = dataDirectory ?? Path.Combine(Path.GetTempPath(), "RobusterHomeLoader", "addon-data");
        _disabled = new HashSet<string>(stateStore?.LoadDisabled() ?? [], StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<ILauncherAddon> Addons =>
        _entries.Where(entry => entry.IsInitialized).Select(entry => entry.Addon).ToList();

    public IReadOnlyList<AddonNavigationTab> NavigationTabs => Active().SelectMany(bucket => bucket.Tabs).ToList();
    public IReadOnlyList<ThemeContribution> Themes => Active().SelectMany(bucket => bucket.Themes).ToList();
    public IReadOnlyList<AddonSettingsSection> SettingsSections => Active().SelectMany(bucket => bucket.Sections).ToList();
    public IReadOnlyList<AddonCommand> Commands => Active().SelectMany(bucket => bucket.Commands).ToList();

    public IReadOnlyDictionary<string, Func<object, object>> NavigationDecorators =>
        Active().SelectMany(bucket => bucket.Decorators)
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<AddonState> States => _entries.Select(CreateState).ToList();

    public IReadOnlyList<string> LoadFailures => _loadFailures;
    public ILauncherShell? Shell => _shell;
    public IEventBus EventBus => _eventBus;

    public Task DiscoverAndLoadAddonsAsync(string addonsDirectory, CancellationToken cancellationToken = default) =>
        RescanAsync(addonsDirectory, cancellationToken);

    public async Task RescanAsync(string addonsDirectory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(addonsDirectory);
        _addonsDirectory = addonsDirectory;

        foreach (var dll in Directory.EnumerateFiles(addonsDirectory, "*.dll", SearchOption.AllDirectories))
        {
            if (_scannedDlls.Contains(dll)) continue;
            _scannedDlls.Add(dll);

            try
            {
                if (!ReferencesAddonContract(dll)) continue;

                var assembly = LoadAddonAssembly(dll);
                var addonTypes = LoadableTypes(assembly)
                    .Where(type => typeof(ILauncherAddon).IsAssignableFrom(type) && !type.IsInterface && !type.IsAbstract)
                    .ToList();

                foreach (var type in addonTypes)
                {
                    if (_entries.Any(entry => entry.AddonType == type)) continue;
                    if (Activator.CreateInstance(type) is not ILauncherAddon addon) continue;

                    var entry = new AddonEntry { AddonType = type, Addon = addon, DllPath = dll };
                    _entries.Add(entry);
                    if (!_disabled.Contains(addon.Id)) await StartAsync(entry, cancellationToken: cancellationToken);
                    _logger.Information("Loaded launcher addon {Name} v{Version}", addon.Name, addon.Version);
                }
            }
            catch (BadImageFormatException)
            {
            }
            catch (Exception ex)
            {
                _loadFailures.Add($"{Path.GetFileName(dll)}: {ex.Message}");
                _logger.Error(ex, "Failed to load addon from {DllPath}", dll);
            }
        }

        Changed?.Invoke();
    }

    public async Task SetEnabledAsync(string addonId, bool enabled, CancellationToken cancellationToken = default)
    {
        var entry = _entries.FirstOrDefault(item => string.Equals(item.Addon.Id, addonId, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return;

        if (enabled) _disabled.Remove(entry.Addon.Id);
        else _disabled.Add(entry.Addon.Id);
        _stateStore?.SaveDisabled(_disabled);

        await StopAsync(entry);
        if (enabled) await StartAsync(entry, true, cancellationToken);
        Changed?.Invoke();
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in _entries.Where(entry => entry.IsInitialized))
            await StopAsync(entry);
    }

    public async Task<LaunchResult> RunLaunchInterceptorsAsync(LaunchRequest request)
    {
        foreach (var interceptor in Active().SelectMany(bucket => bucket.Interceptors))
        {
            try
            {
                var result = await interceptor(request);
                if (!result.Proceed) return result;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Addon launch interceptor failed");
            }
        }

        return LaunchResult.Continue;
    }

    internal void AddTab(AddonNavigationTab tab) => _host.Tabs.Add(tab);
    internal void AddTheme(ThemeContribution theme) => _host.Themes.Add(theme);
    internal void AddSettingsSection(AddonSettingsSection section) => _host.Sections.Add(section);
    internal void AddCommand(AddonCommand command) => _host.Commands.Add(command);
    internal void AddLaunchInterceptor(Func<LaunchRequest, Task<LaunchResult>> interceptor) => _host.Interceptors.Add(interceptor);
    internal void SetNavigationDecorator(string tabId, Func<object, object> decorator) => _host.Decorators[tabId] = decorator;

    private AddonState CreateState(AddonEntry entry)
    {
        var addon = entry.Addon;
        var counts = entry.IsInitialized ? entry.Bucket.Counts : entry.LastCounts;
        return new AddonState(addon.Id, addon.Name, addon.Version, addon.Author, addon.Description,
            !_disabled.Contains(addon.Id), entry.IsInitialized, entry.LoadError, entry.DllPath,
            counts.Tabs, counts.Themes, counts.Sections, counts.Commands, counts.Interceptors, counts.DecoratesPages);
    }

    private static bool ReferencesAddonContract(string path)
    {
        using var file = File.OpenRead(path);
        using var pe = new PEReader(file);
        if (!pe.HasMetadata) return false;

        var metadata = pe.GetMetadataReader();
        var contractName = typeof(ILauncherAddon).Assembly.GetName().Name ?? string.Empty;
        foreach (var handle in metadata.AssemblyReferences)
            if (metadata.StringComparer.Equals(metadata.GetAssemblyReference(handle).Name, contractName)) return true;
        return false;
    }

    private static Assembly LoadAddonAssembly(string path)
    {
        var simpleName = Path.GetFileNameWithoutExtension(path);
        var alreadyLoaded = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly => string.Equals(assembly.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase));
        return alreadyLoaded ?? Assembly.LoadFrom(path);
    }

    private static Type[] LoadableTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { return [.. ex.Types.Where(type => type != null)!]; }
    }

    private IEnumerable<ContributionBucket> Active()
    {
        yield return _host;
        foreach (var entry in _entries)
            if (entry.IsInitialized) yield return entry.Bucket;
    }

    private async Task StartAsync(AddonEntry entry, bool freshInstance = false, CancellationToken cancellationToken = default)
    {
        if (freshInstance)
        {
            try
            {
                entry.Addon = Activator.CreateInstance(entry.AddonType) as ILauncherAddon
                    ?? throw new InvalidOperationException($"{entry.AddonType.Name} is not a launcher addon");
            }
            catch (Exception ex)
            {
                entry.LoadError = ex.Message;
                _logger.Error(ex, "Failed to create addon {Name}", entry.AddonType.Name);
                return;
            }
        }

        entry.Bucket.Clear();
        try
        {
            var dataDirectory = Path.Combine(_dataDirectory, entry.Addon.Id);
            Directory.CreateDirectory(dataDirectory);
            await entry.Addon.InitializeAsync(new AddonContext(_services, _eventBus, entry.Bucket, this, dataDirectory), cancellationToken);
            entry.IsInitialized = true;
            entry.LoadError = null;
            _eventBus.Publish(new AddonLoadedEvent(entry.Addon.Id, entry.Addon.Name));
            _logger.Information("Started launcher addon {Name}", entry.Addon.Name);
        }
        catch (Exception ex)
        {
            entry.Bucket.Clear();
            entry.IsInitialized = false;
            entry.LoadError = ex.Message;
            _logger.Error(ex, "Failed to initialize addon {Name}", entry.Addon.Name);
        }
    }

    private async Task StopAsync(AddonEntry entry)
    {
        if (entry.IsInitialized)
        {
            try { await entry.Addon.ShutdownAsync(); }
            catch (Exception ex) { _logger.Warning(ex, "Addon {Name} failed to shut down", entry.Addon.Name); }
            entry.LastCounts = entry.Bucket.Counts;
        }

        entry.Bucket.Clear();
        entry.IsInitialized = false;
    }

    private sealed class AddonContext(
        IServiceProvider services,
        IEventBus eventBus,
        ContributionBucket bucket,
        AddonManager manager,
        string addonDataDirectory) : IAddonContext
    {
        public IServiceProvider Services { get; } = services;
        public IEventBus EventBus { get; } = eventBus;
        public string AddonDataDirectory { get; } = addonDataDirectory;
        public ILauncherShell Shell => manager.Shell ?? new DetachedShell();

        public void RegisterNavigationTab(AddonNavigationTab tab) => bucket.Tabs.Add(tab);
        public void DecorateNavigationTab(string tabId, Func<object, object> decorator) => bucket.Decorators[tabId] = decorator;
        public void RegisterTheme(ThemeContribution theme) => bucket.Themes.Add(theme);
        public void RegisterSettingsSection(AddonSettingsSection section) => bucket.Sections.Add(section);
        public void RegisterCommandPaletteEntry(AddonCommand command) => bucket.Commands.Add(command);
        public void RegisterLaunchInterceptor(Func<LaunchRequest, Task<LaunchResult>> interceptor) => bucket.Interceptors.Add(interceptor);

        public IDisposable RegisterHook<T>(Action<T> handler) where T : class
        {
            var subscription = EventBus.SubscribeScoped(handler);
            bucket.Hooks.Add(subscription);
            return subscription;
        }
    }

    private sealed class DetachedShell : ILauncherShell
    {
        public NavPanelPosition Position { get; set; } = NavPanelPosition.Bottom;
        public IReadOnlyList<string> TabOrder { get; private set; } = [];
        public void MoveTab(string tabId, int newIndex) { }
        public event Action? LayoutChanged { add { } remove { } }
    }
}
