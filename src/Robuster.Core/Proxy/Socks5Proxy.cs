namespace Robuster.Core.Proxy;

/// <summary>
/// A SOCKS5 endpoint expressed the way <see cref="Socks5Tunnel"/> and the loopback bridge consume it.
/// Deliberately separate from <see cref="ProxyConfig"/>: .NET's <c>HttpClient</c> has no SOCKS5
/// support, so this type is never handed to <c>IWebProxy</c>.
/// </summary>
public sealed record Socks5Proxy(string Host, int Port, string? Username = null, string? Password = null);
