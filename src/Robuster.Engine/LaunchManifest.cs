using System.Text.Json;
using Robuster.Core.Paths;
using Robuster.Modding;

namespace Robuster.Engine;

public static class LaunchManifest
{
    public const string FileName = "robuster_launch.json";
    public const string ConfigEnvironmentVariable = "ROBUSTER_CONFIG_PATH";

    public static RobusterLaunchConfig FromSelection(
        IEnumerable<IRobusterMod> activeMods,
        IEnumerable<ResourcePack> activeResourcePacks,
        GameLoggingOptions? logging = null,
        RobusterLaunchHwidConfig? hwid = null)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var mods = new List<string>();
        var seen = new HashSet<string>(comparer);

        foreach (var mod in activeMods)
        {
            if (!mod.IsEnabled) continue;
            var path = mod.FilePath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            var full = Path.GetFullPath(path);
            if (seen.Add(full))
                mods.Add(full);
        }

        var packs = activeResourcePacks
            .Where(pack => pack.IsEnabled)
            .OrderBy(pack => pack.Priority)
            .Select(pack => pack.DirectoryPath)
            .Where(Directory.Exists)
            .ToList();

        RobusterLaunchLoggingConfig? launchLogging = null;
        if (logging != null && logging.HasAnyClientOrLoaderLogging)
        {
            launchLogging = new RobusterLaunchLoggingConfig(
                logging.LogLoader,
                logging.LogLoaderDebug,
                logging.LogLoaderTrace,
                logging.SeparateModLogger);
        }

        var launchHwid = hwid is { Enabled: true } ? hwid : null;

        return new RobusterLaunchConfig(mods, packs, launchLogging, launchHwid);
    }

    public static string? WriteIfNeeded(RobusterLaunchConfig config)
    {
        if (config.ModDllPaths.Count == 0 &&
            config.ResourcePackDirectories.Count == 0 &&
            config.Logging == null &&
            config.Hwid is not { Enabled: true })
            return null;

        LauncherPaths.EnsureDirectories();
        var path = Path.Combine(LauncherPaths.DirUserData, FileName);
        File.WriteAllText(path, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    public static IReadOnlyList<string> ReadExistingModulePaths(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("mods", out var mods))
            return [];

        var paths = new List<string>();
        foreach (var entry in mods.EnumerateArray())
        {
            var value = entry.GetString();
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (File.Exists(value))
                paths.Add(Path.GetFullPath(value));
        }

        return paths;
    }
}
