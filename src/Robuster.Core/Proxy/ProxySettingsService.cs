using Robuster.Core.Storage;
using Serilog;

namespace Robuster.Core.Proxy;

public sealed class ProxySettingsService
{
    private const string ConfigKey = "proxy.config";

    private readonly ConfigRepository _config;
    private readonly ILogger _logger = Log.ForContext<ProxySettingsService>();

    public ProxySettingsService(ConfigRepository config)
    {
        _config = config;

        ProxyConfig? stored = null;
        try
        {
            stored = ProxyConfig.FromStorageString(
                _config.GetValueAsync(ConfigKey, (string?)null).GetAwaiter().GetResult());
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to read stored proxy settings");
        }

        if (stored != null)
        {
            // Honour what the user left behind: a profile that was switched on stays on after a
            // restart. It used to be force-disabled here, which meant every launch started with
            // no proxy and the server list died until the profile was re-applied by hand.
            Current = stored;
            if (Current.Enabled)
                _logger.Information("Restoring proxy from previous session: {Kind} {Host}:{Port}",
                    Current.Kind, Current.Host, Current.Port);
            return;
        }

        // First run ever: adopt whatever proxy profile the official SS14 launcher already uses,
        // so players with a local SOCKS5 endpoint (their VPN client) need no manual setup.
        var adopted = SafeAdoptOfficialProxy();
        Current = adopted ?? new ProxyConfig();
        if (Current.Enabled)
        {
            _logger.Information("Adopted official launcher proxy profile: {Kind} {Host}:{Port}",
                Current.Kind, Current.Host, Current.Port);
            Persist(Current);
        }
    }

    public ProxyConfig Current { get; private set; }

    public bool IsEnabled => Current.Enabled && Current.IsComplete && !SessionDisabled;

    /// <summary>
    /// Active SOCKS5 endpoint for the tunnel, or null. Resolved per request so switching a profile
    /// does not need the shared HttpClient to be rebuilt.
    /// </summary>
    public Socks5Proxy? CurrentSocks5 => IsEnabled ? Current.AsSocks5() : null;

    /// <summary>
    /// Set when the restored/adopted proxy turned out to be unreachable this session. The stored
    /// profile is kept, but traffic falls back to a direct connection instead of hanging.
    /// </summary>
    public bool SessionDisabled { get; private set; }

    public event Action? Changed;

    public async Task SaveAsync(ProxyConfig config)
    {
        Current = config;
        // Saving is an explicit user action, so it clears any automatic session fallback.
        SessionDisabled = false;
        await _config.SetValueAsync(ConfigKey, config.ToStorageString());
        Changed?.Invoke();
    }

    public async Task DisableAsync()
    {
        Current = Current with { Enabled = false };
        SessionDisabled = false;
        await _config.SetValueAsync(ConfigKey, Current.ToStorageString());
        Changed?.Invoke();
    }

    /// <summary>
    /// Gives up on the current proxy for this session only (after a confirmed failure) and keeps
    /// the saved profile intact for the next launch.
    /// </summary>
    public void DisableForSession(string reason)
    {
        if (SessionDisabled) return;
        SessionDisabled = true;
        _logger.Warning("Proxy disabled for this session: {Reason}. Downloads continue directly.", reason);
        Changed?.Invoke();
    }

    private static ProxyConfig? SafeAdoptOfficialProxy()
    {
        try
        {
            return OfficialProxyImporter.TryReadSelectedProxy();
        }
        catch
        {
            return null;
        }
    }

    private void Persist(ProxyConfig config)
    {
        try
        {
            _config.SetValueAsync(ConfigKey, config.ToStorageString()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to persist adopted proxy settings");
        }
    }
}
