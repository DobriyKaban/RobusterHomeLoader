using Robuster.Core.Storage;

namespace Robuster.Core.Proxy;

public sealed class ProxySettingsService
{
    private readonly ConfigRepository _config;

    public ProxySettingsService(ConfigRepository config)
    {
        _config = config;
        try
        {
            Current = ProxyConfig.FromStorageString(
                _config.GetValueAsync("proxy.config", (string?)null).GetAwaiter().GetResult()) ?? new ProxyConfig();
        }
        catch
        {
            Current = new ProxyConfig();
        }

        // Proxy never auto-enables on launch: start disabled every session,
        // the user turns it on manually when needed.
        Current = Current with { Enabled = false };
    }

    public ProxyConfig Current { get; private set; }

    public bool IsEnabled => Current.Enabled && Current.IsComplete;

    public event Action? Changed;

    public async Task SaveAsync(ProxyConfig config)
    {
        Current = config;
        await _config.SetValueAsync("proxy.config", config.ToStorageString());
        Changed?.Invoke();
    }

    public async Task DisableAsync()
    {
        Current = Current with { Enabled = false };
        await _config.SetValueAsync("proxy.config", Current.ToStorageString());
        Changed?.Invoke();
    }
}