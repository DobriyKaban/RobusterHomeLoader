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