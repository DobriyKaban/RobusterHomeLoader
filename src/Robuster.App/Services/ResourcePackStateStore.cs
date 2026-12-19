using System.Text.Json;
using Robuster.Core.Storage;
using Robuster.Modding;

namespace Robuster.App.Services;

public sealed record ResourcePackSavedState(string Id, bool IsEnabled, int Priority);

public static class ResourcePackStateStore
{
    private const string Key = "resourcepacks.state";

    public static List<ResourcePackSavedState>? Load(ConfigRepository? config)
    {
        if (config == null) return null;
        try
        {
            var raw = config.GetValueAsync(Key, (string?)null).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return JsonSerializer.Deserialize<List<ResourcePackSavedState>>(raw);
        }
        catch
        {
            return null;
        }
    }

    public static void Apply(ResourcePackManager manager, ConfigRepository? config)
    {
        var saved = Load(config);
        if (saved == null || saved.Count == 0) return;

        var byId = saved
            .GroupBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var nextPriority = saved.Min(entry => entry.Priority) - 1;
        foreach (var pack in manager.Packs)
        {
            if (byId.TryGetValue(pack.Id, out var state))
            {
                pack.IsEnabled = state.IsEnabled;
                pack.Priority = state.Priority;
            }
            else
            {
                pack.IsEnabled = true;
                pack.Priority = nextPriority--;
            }
        }
    }

    public static void Save(IEnumerable<ResourcePack> packs, ConfigRepository? config)
    {
        if (config == null) return;
        var payload = packs
            .Select(pack => new ResourcePackSavedState(pack.Id, pack.IsEnabled, pack.Priority))
            .ToArray();
        try
        {
            config.SetValueAsync(Key, JsonSerializer.Serialize(payload)).GetAwaiter().GetResult();
        }
        catch
        {
        }
    }
}

