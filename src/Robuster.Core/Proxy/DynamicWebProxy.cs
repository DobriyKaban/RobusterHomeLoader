using System.Net;

namespace Robuster.Core.Proxy;

/// <summary>
/// Reads the proxy settings on every request, so enabling or changing an HTTP proxy takes effect
/// without recreating the shared HttpClient.
///
/// SOCKS5 profiles deliberately report "no proxy" here: .NET's HttpClient implements only HTTP
/// CONNECT, so handing it a <c>socks5://</c> Uri would make it speak HTTP to a SOCKS port. SOCKS5
/// is tunnelled in <see cref="LauncherHttp.CreateHandler"/>'s ConnectCallback instead, driven by
/// <see cref="ProxySettingsService.CurrentSocks5"/>.
/// </summary>
public sealed class DynamicWebProxy(ProxySettingsService settings) : IWebProxy
{
    public ICredentials? Credentials
    {
        get
        {
            var config = settings.Current;
            if (!settings.IsEnabled || config.Kind != ProxyKind.Http || string.IsNullOrWhiteSpace(config.Username))
                return null;
            return new NetworkCredential(config.Username, config.Password);
        }
        set { }
    }

    public Uri? GetProxy(Uri destination) => settings.IsEnabled ? settings.Current.AsHttpProxy()?.GetProxy(destination) : null;

    public bool IsBypassed(Uri host) => !settings.IsEnabled || host.IsLoopback;
}
