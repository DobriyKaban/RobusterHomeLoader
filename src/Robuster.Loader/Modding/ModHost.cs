using System.Reflection;
using HarmonyLib;
using Robuster.Modding;
using Robuster.Modding.Stealth;

namespace Robuster.Loader.Modding;

public class ModHost
{
    private static ModHost? _instance;
    public static ModHost Instance => _instance ??= new ModHost();

    private readonly List<IRobusterMod> _runtimeMods = [];
    private Harmony? _harmony;
    public Harmony Harmony => _harmony ??= new Harmony("robuster.client.gate");
    private readonly IRobusterLogger _logger = RobusterLog.ForContext<ModHost>();
    private Assembly? _clientAssembly;
    private Assembly? _sharedAssembly;
    public Assembly? SharedAssembly => _sharedAssembly ??= AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "Robust.Shared");

    public bool HasActiveMods => _runtimeMods.Count > 0 || _payloadCount > 0;
    private int _payloadCount;

    public void Preload(Assembly clientAssembly)
    {
        _clientAssembly = clientAssembly;

        var configPath = Environment.GetEnvironmentVariable("ROBUSTER_CONFIG_PATH");
        if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath))
        {
            _logger.Information("No Robuster launch config specified.");
            return;
        }

        try
        {
            var json = File.ReadAllText(configPath);
            var payloadPaths = ContentModuleBinder.PathsFromManifest(json).ToList();
            payloadPaths.AddRange(DiscoverLegacyIds(json, payloadPaths));
            payloadPaths = payloadPaths
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(File.Exists)
                .ToList();

            _payloadCount = payloadPaths.Count;
            ContentModuleBinder.Prepare(payloadPaths);
            CollectRuntimeMods(payloadPaths);

            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var hasResourcePacks = doc.RootElement.TryGetProperty("resource_packs", out var resPacksElement)
                                   && resPacksElement.GetArrayLength() > 0;

            HwidSpoofer.ConfigureFromJson(json);
            var hasHwidSpoof = HwidSpoofer.IsEnabled;

            if (HasActiveMods || hasResourcePacks || hasHwidSpoof)
            {
                StealthManager.RegisterInfrastructureAssemblies();
                StealthManager.RegisterHiddenAssembly(typeof(ModHost).Assembly);
                StealthManager.RegisterHiddenAssembly(typeof(Harmony).Assembly);
                SentryPatcher.PatchStealth(Harmony);
                SentryPatcher.PatchModLoader(Harmony, OnEngineLoaded);
                if (HasActiveMods || hasResourcePacks)
                {
                    SentryPatcher.PatchJammer(Harmony, clientAssembly);
                    ModuleInjector.Attach(Harmony);
                }
            }

            if (hasHwidSpoof)
                HwidSpoofer.PatchEngineTypes(Harmony);

            if (hasResourcePacks)
            {
                var dirs = resPacksElement.EnumerateArray().Select(e => e.GetString()!).Where(Directory.Exists);
                ResourceSwapper.Initialize(dirs, clientAssembly, Harmony);
            }

            _logger.Information("ModHost queued {Payload} side-load DLLs and {Runtime} runtime adapters.", _payloadCount, _runtimeMods.Count);

            var context = new ModContext(_clientAssembly, SharedAssembly, Harmony, _logger);
            foreach (var mod in _runtimeMods)
            {
                try
                {
                    _logger.Information("Executing OnPreload for mod: {Name}", mod.Name);
                    mod.OnPreload(context);
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Failed OnPreload for mod {Name}", mod.Name);
                }
            }
        }
        finally
        {
            EnvironmentScrubber.Consume("ROBUSTER_CONFIG_PATH");
        }
    }

    public void OnEngineLoaded()
    {
        if (HwidSpoofer.IsEnabled)
        {
            SentryPatcher.PatchEngineStealth(Harmony, SharedAssembly);
            HwidSpoofer.PatchContentTypes(Harmony);
        }

        if (!HasActiveMods) return;

        SentryPatcher.PatchEngineStealth(Harmony, SharedAssembly);

        var initUninlined = Robuster.Modding.Injection.CallSiteUninliner.EnsureCallersUninlined(Harmony);
        if (initUninlined > 0)
            _logger.Information("Un-inlined {Count} JIT call site(s) on ModRunLevel.Init.", initUninlined);

        _ = Task.Run(async () =>
        {
            await Task.Delay(2000);
            var late = Robuster.Modding.Injection.CallSiteUninliner.EnsureCallersUninlined(Harmony);
            if (late > 0)
                _logger.Information("Un-inlined {Count} deferred JIT call site(s).", late);
        });

        if (_runtimeMods.Count == 0) return;

        var context = new ModContext(_clientAssembly, SharedAssembly, Harmony, _logger);
        foreach (var mod in _runtimeMods)
        {
            try
            {
                _logger.Information("Executing OnEngineLoaded for mod: {Name}", mod.Name);
                mod.OnEngineLoaded(context);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed OnEngineLoaded for mod {Name}", mod.Name);
            }
        }
    }

    private void CollectRuntimeMods(IReadOnlyList<string> payloadPaths)
    {
        var reader = new ModMetadataReader();
        foreach (var path in payloadPaths)
        {
            try
            {
                foreach (var descriptor in reader.Read(path))
                {
                    if (descriptor.Format is ModFormat.Subverter or ModFormat.Marsey)
                        continue;

                    if (_runtimeMods.Any(mod => mod.Id == descriptor.Id))
                        continue;

                    _runtimeMods.Add(new CatalogMod(descriptor));
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Could not classify payload {Path}", path);
            }
        }
    }

    private static IEnumerable<string> DiscoverLegacyIds(string json, IReadOnlyList<string> alreadyResolved)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("mods", out var modsElement))
            yield break;

        var unresolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in modsElement.EnumerateArray())
        {
            var value = entry.GetString();
            if (string.IsNullOrWhiteSpace(value) || File.Exists(value))
                continue;
            unresolved.Add(value);
        }

        if (unresolved.Count == 0)
            yield break;

        var searchDirs = new List<string>();
        var configDir = Path.GetDirectoryName(Environment.GetEnvironmentVariable("ROBUSTER_CONFIG_PATH"));
        if (!string.IsNullOrEmpty(configDir)) searchDirs.Add(Path.Combine(configDir, "mods"));
        searchDirs.Add(Path.Combine(AppContext.BaseDirectory, "mods"));
        searchDirs.Add(Path.Combine(AppContext.BaseDirectory, "..", "mods"));
        searchDirs.Add(Path.Combine(AppContext.BaseDirectory, "..", "..", "data", "mods"));

        var manager = new ModManager();
        manager.DiscoverMods(searchDirs);
        var known = new HashSet<string>(alreadyResolved, StringComparer.OrdinalIgnoreCase);
        foreach (var mod in manager.GetSelectedMods(unresolved))
        {
            if (mod is CatalogMod catalog && known.Add(catalog.AssemblyPath))
                yield return catalog.AssemblyPath;
        }
    }
}
