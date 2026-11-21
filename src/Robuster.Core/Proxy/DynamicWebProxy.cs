using System.Net;

namespace Robuster.Core.Proxy;

/// <summary>
/// Reads the proxy settings on every request, so enabling or changing the proxy
/// takes effect without recreating the shared HttpClient.
/// </summary>
public sealed class DynamicWebProxy(ProxySettingsService settings) : IWebProxy
{
    public ICredentials? Credentials
    {
        get
        {
            var config = settings.Current;
            if (!config.Enabled || string.IsNullOrWhiteSpace(config.Username)) return null;
            return new NetworkCredential(config.Username, config.Password);
        }
        set { }
    }

    public Uri? GetProxy(Uri destination) => settings.IsEnabled ? settings.Current.BuildUri() : null;

    public bool IsBypassed(Uri host) => !settings.IsEnabled;
}