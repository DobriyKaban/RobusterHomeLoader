using System.Net;
using System.Text.Json;

namespace Robuster.Core.Proxy;

public enum ProxyKind
{
    Http,
    Socks5
}

public sealed record ProxyConfig
{
    public bool Enabled { get; init; }
    public ProxyKind Kind { get; init; } = ProxyKind.Http;
    public string Host { get; init; } = "";
    public int Port { get; init; } = 8080;
    public string Username { get; init; } = "";
    public string Password { get; init; } = "";

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Host) &&
        Port is > 0 and <= 65535 &&
        Uri.CheckHostName(Host) != UriHostNameType.Unknown;

    public Uri BuildUri()
    {
        var scheme = Kind == ProxyKind.Socks5 ? "socks5" : "http";
        var host = Host.Trim();
        if (host.Contains(':') && !host.StartsWith('['))
            host = $"[{host}]";
        return new Uri($"{scheme}://{host}:{Port}");
    }

    public IWebProxy CreateProxy()
    {
        var proxy = new WebProxy(BuildUri());
        if (!string.IsNullOrWhiteSpace(Username))
            proxy.Credentials = new NetworkCredential(Username, Password);
        return proxy;
    }

    /// <summary>
    /// SOCKS5 endpoint for the tunnel in <see cref="LauncherHttp.CreateHandler"/>, or null when
    /// this profile is not an enabled, complete SOCKS5 profile. .NET's HttpClient has no SOCKS5
    /// support, so it must not be handed over as an <see cref="IWebProxy"/>.
    /// </summary>
    public Socks5Proxy? AsSocks5()
        => Enabled && Kind == ProxyKind.Socks5 && IsComplete
            ? new Socks5Proxy(Host.Trim(), Port,
                string.IsNullOrWhiteSpace(Username) ? null : Username,
                string.IsNullOrEmpty(Password) ? null : Password)
            : null;

    /// <summary>HTTP proxy for <see cref="IWebProxy"/> plumbing, or null unless this is an enabled HTTP profile.</summary>
    public IWebProxy? AsHttpProxy()
        => Enabled && Kind == ProxyKind.Http && IsComplete ? CreateProxy() : null;

    public string ToStorageString() => JsonSerializer.Serialize(this, LauncherHttp.JsonOptions);

    public static ProxyConfig? FromStorageString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try
        {
            return JsonSerializer.Deserialize<ProxyConfig>(value, LauncherHttp.JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}