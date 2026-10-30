using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using Robuster.Modding;
using Robuster.Modding.Stealth;

namespace Robuster.Loader.Modding;

public class ModHost
{
    private static ModHost? _instance;
    public static ModHost Instance => _instance ??= new ModHost();

    private readonly List<IRobusterMod> _activeMods = [];
    private Harmony? _harmony;
    public Harmony Harmony => _harmony ??= new Harmony("robuster.modhost");
    private readonly IRobusterLogger _logger = RobusterLog.ForContext<ModHost>();
    private Assembly? _clientAssembly;
    private Assembly? _sharedAssembly;
    public Assembly? SharedAssembly => _sharedAssembly ??= AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "Robust.Shared");

    public bool HasActiveMods => _activeMods.Count > 0;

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
            using var doc = JsonDocument.Parse(json);

            if (doc.RootElement.TryGetProperty("mods", out var modsElement))
            {
                var modManager = new ModManager();
                var modIds = new HashSet<string>(modsElement.EnumerateArray().Select(e => e.GetString()!), StringComparer.OrdinalIgnoreCase);

                var searchDirs = new List<string>();
                var configDir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(configDir)) searchDirs.Add(Path.Combine(configDir, "mods"));
                searchDirs.Add(Path.Combine(AppContext.BaseDirectory, "mods"));
                searchDirs.Add(Path.Combine(AppContext.BaseDirectory, "..", "mods"));

                modManager.DiscoverMods(searchDirs);

                foreach (var mod in modManager.GetSelectedMods(modIds))
                {
                    if (!_activeMods.Any(am => am.Id == mod.Id))
                    {
                        _activeMods.Add(mod);
                    }
                }
            }

            var hasResourcePacks = doc.RootElement.TryGetProperty("resource_packs", out var resPacksElement)
                                   && resPacksElement.GetArrayLength() > 0;

            if (_activeMods.Count > 0 || hasResourcePacks)
            {
                StealthManager.RegisterHiddenAssembly(typeof(ModHost).Assembly);
                StealthManager.RegisterHiddenAssembly(typeof(Harmony).Assembly);

                SentryPatcher.PatchGameControllerEarly(Harmony, clientAssembly);

                SentryPatcher.PatchStealth(Harmony);

                SentryPatcher.PatchModLoader(Harmony, () => OnEngineLoaded());

                SentryPatcher.PatchJammer(Harmony, clientAssembly);
            }

            if (hasResourcePacks)
            {
                var dirs = resPacksElement.EnumerateArray().Select(e => e.GetString()!).Where(Directory.Exists);
                ResourceSwapper.Initialize(dirs, clientAssembly, Harmony);
            }

            _logger.Information("ModHost loaded {Count} active mods.", _activeMods.Count);

            var context = new ModContext(_clientAssembly, SharedAssembly, Harmony, _logger);
            foreach (var mod in _activeMods)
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
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to initialize ModHost from config");
        }
    }

    public void OnEngineLoaded()
    {
        if (_activeMods.Count == 0) return;

        SentryPatcher.PatchEngineStealth(Harmony, SharedAssembly);

        var context = new ModContext(_clientAssembly, SharedAssembly, Harmony, _logger);
        foreach (var mod in _activeMods)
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
}
