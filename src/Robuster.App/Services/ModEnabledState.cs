using System.Text.Json;
using Robuster.Core.Storage;
using Robuster.Modding;

namespace Robuster.App.Services;

public static class ModEnabledState
{
    private const string Key = "mods.enabled";
    private const string InjectionModeKey = "mods.injectionMode";
    private const string PreloadModeValue = "preload";
    private const string RuntimeModeValue = "runtime";

    public static bool IsRuntimeInjectionMode(ConfigRepository? config)
    {
        if (config == null) return false;
        try
        {
            var value = config.GetValueAsync(InjectionModeKey, PreloadModeValue).GetAwaiter().GetResult();
            return string.Equals(value, RuntimeModeValue, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void SaveInjectionMode(ConfigRepository? config, bool isRuntime)
    {
        if (config == null) return;
        try
        {
            config.SetValueAsync(InjectionModeKey, isRuntime ? RuntimeModeValue : PreloadModeValue).GetAwaiter().GetResult();
        }
        catch
        {
        }
    }

    public static HashSet<string>? Load(ConfigRepository config)
    {
        try
        {
            var value = config.GetValueAsync(Key, (string?)null).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(value)) return null;
            var ids = JsonSerializer.Deserialize<string[]>(value);
            return ids == null
                ? null
                : new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return null;
        }
    }

    public static void Apply(ModManager manager, ConfigRepository config)
    {
        var enabled = Load(config);
        foreach (var mod in manager.Mods)
            mod.IsEnabled = enabled?.Contains(mod.Id) ?? false;
    }

    public static void Save(IEnumerable<IRobusterMod> mods, ConfigRepository config)
    {
        var ids = mods.Where(mod => mod.IsEnabled).Select(mod => mod.Id).ToArray();
        try
        {
            config.SetValueAsync(Key, JsonSerializer.Serialize(ids)).GetAwaiter().GetResult();
        }
        catch
        {
        }
    }
}