using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using Robuster.Core.Proxy;

namespace Robuster.Core;

public static class LauncherHttp
{
    public const string UserAgent = "SS14.Launcher/1.0.0 (RobusterHomeLoader)";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static HttpClient CreateClient(TimeSpan timeout, IWebProxy? proxy = null, Func<Socks5Proxy?>? socks5 = null) => new(CreateHandler(proxy, socks5))
    {
        Timeout = timeout
    };

    /// <summary>
    /// Builds the handler used for every launcher request.
    ///
    /// <paramref name="socks5"/> is resolved per attempt so a profile can be switched on or off
    /// without recreating the shared HttpClient. SOCKS5 cannot be expressed through
    /// <see cref="IWebProxy"/> — .NET's HttpClient only implements HTTP CONNECT — so the tunnel is
    /// performed inside <c>ConnectCallback</c> by <see cref="Socks5Tunnel"/>. When a SOCKS5 endpoint
    /// is active the caller must leave <paramref name="proxy"/> unset, otherwise the handler would
    /// try to speak HTTP to the SOCKS port.
    /// </summary>
    public static HttpMessageHandler CreateHandler(IWebProxy? proxy = null, Func<Socks5Proxy?>? socks5 = null)
        => new SocketsHttpHandler
        {
            ConnectCallback = async (context, cancellationToken) =>
            {
                var tunnel = socks5?.Invoke();
                if (tunnel != null)
                {
                    var stream = await Socks5Tunnel.ConnectAsync(tunnel, context.DnsEndPoint, cancellationToken);
                    return stream;
                }

                return await PreferIPv4ConnectAsync(context, cancellationToken);
            },
            Proxy = proxy,
            UseProxy = proxy != null,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            // OCSP/CRL servers are often blocked in some regions (e.g., Russia).
            // Without this, all HTTPS connections fail with CRYPT_E_REVOCATION_OFFLINE.
            SslOptions = new SslClientAuthenticationOptions
            {
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }
        };

    private static async ValueTask<Stream> PreferIPv4ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var endPoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endPoint.Host, cancellationToken);
        Exception? lastError = null;

        foreach (var address in addresses.OrderByDescending(a => a.AddressFamily == AddressFamily.InterNetwork))
        {
            try
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(address, endPoint.Port, cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        throw lastError ?? new SocketException((int)SocketError.HostUnreachable);
    }

    public static void AddUserAgent(HttpClient client)
    {
        if (!client.DefaultRequestHeaders.UserAgent.Any())
            client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }
}
