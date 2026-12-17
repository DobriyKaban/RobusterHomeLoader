using System.Text.Json;
using Robuster.Core.Storage;
using Robuster.Extensibility;

namespace Robuster.App.Services;

public sealed class AddonStateStore(ConfigRepository config) : IAddonStateStore
{
    private const string Key = "addons.disabled";

    public IReadOnlyCollection<string> LoadDisabled()
    {
        try
        {
            var raw = config.GetValueAsync(Key, (string?)null).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(raw)) return [];
            return JsonSerializer.Deserialize<List<string>>(raw) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public void SaveDisabled(IEnumerable<string> ids) =>
        _ = config.SetValueAsync(Key, JsonSerializer.Serialize(ids.ToList()));
}
