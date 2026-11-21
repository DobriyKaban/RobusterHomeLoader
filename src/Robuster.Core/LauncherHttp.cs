using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Robuster.Core;

public static class LauncherHttp
{
    public const string UserAgent = "SS14.Launcher/1.0.0 (RobusterHomeLoader)";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static HttpClient CreateClient(TimeSpan timeout, IWebProxy? proxy = null) => new(CreateHandler(proxy))
    {
        Timeout = timeout
    };

    public static HttpMessageHandler CreateHandler(IWebProxy? proxy = null) => new SocketsHttpHandler
    {
        ConnectCallback = PreferIPv4ConnectAsync,
        Proxy = proxy,
        UseProxy = proxy != null,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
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
