using System.Text.Json;
using Robuster.Core.Storage;
using Robuster.Modding;

namespace Robuster.App.Services;

public static class ModEnabledState
{
    private const string Key = "mods.enabled";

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
            // A failed settings write must not break the mods page.
        }
    }
}