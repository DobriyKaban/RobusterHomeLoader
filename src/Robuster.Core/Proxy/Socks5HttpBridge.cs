using System.Net;
using System.Net.Sockets;
using System.Text;
using Serilog;

namespace Robuster.Core.Proxy;

/// <summary>
/// A loopback HTTP CONNECT proxy that tunnels onward through a SOCKS5 endpoint.
///
/// Why this exists: .NET's <c>HttpClient</c> implements only HTTP CONNECT and has no SOCKS5
/// support, and it reads no SOCKS-related environment variables. The game client
/// (<c>Robust.Client</c>) therefore cannot be pointed at a <c>socks5://</c> endpoint the way the
/// launcher itself can. This bridge gives the child process an ordinary <c>http://127.0.0.1:port</c>
/// proxy URL and performs the RFC 1928 handshake on its behalf, so a player whose only tunnel is a
/// local SOCKS5 port still reaches hosts that a provider resets by SNI.
/// </summary>
public sealed class Socks5HttpBridge : IDisposable
{
    private readonly ILogger _logger = Log.ForContext<Socks5HttpBridge>();
    private readonly object _gate = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    /// <summary>Loopback URL to hand to a child process as HTTP_PROXY / HTTPS_PROXY.</summary>
    public Uri? ProxyUri { get; private set; }

    public bool IsRunning => _listener != null;

    /// <summary>
    /// Starts listening (once) and returns the loopback URL to hand to a child process.
    /// Null when no SOCKS5 profile is active, so the caller can fall back to a direct connection.
    /// </summary>
    public Uri? EnsureStarted(Socks5Proxy? upstream)
        => upstream == null ? null : EnsureStarted(() => upstream);

    /// <summary>
    /// Same, but the upstream is resolved per connection, so switching or disabling the profile
    /// takes effect without restarting the bridge or respawning the game.
    /// </summary>
    public Uri? EnsureStarted(Func<Socks5Proxy?> upstreamResolver)
    {
        lock (_gate)
        {
            if (_listener != null) return ProxyUri;

            var first = upstreamResolver();
            if (first == null) return null;

            var cts = new CancellationTokenSource();
            TcpListener listener;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to open the loopback SOCKS5 bridge listener");
                cts.Dispose();
                return null;
            }

            _listener = listener;
            _cts = cts;
            ProxyUri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
            _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, upstreamResolver, cts.Token));

            _logger.Information(
                "SOCKS5 bridge listening on {Proxy} for upstream {Host}:{Port}",
                ProxyUri, first.Host, first.Port);

            return ProxyUri;
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, Func<Socks5Proxy?> upstreamResolver, CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(cancel);
                _ = Task.Run(() => HandleAsync(client, upstreamResolver, cancel), cancel);
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.Interrupted ||
                                        ex.SocketErrorCode == SocketError.OperationAborted) { }
        catch (Exception ex)
        {
            _logger.Warning(ex, "SOCKS5 bridge accept loop failed");
        }
    }

    private async Task HandleAsync(TcpClient client, Func<Socks5Proxy?> upstreamResolver, CancellationToken cancel)
    {
        using (client)
        {
            client.NoDelay = true;
            Socks5ProxyStream? tunnel = null;
            // Declared here so the catch block can name the endpoint that failed; it is still null
            // when the request line itself never arrived.
            Socks5Proxy? upstream = null;

            try
            {
                var clientStream = client.GetStream();
                var (method, target) = await ReadRequestLineAsync(clientStream, cancel);

                // Drain the remaining headers; the bridge needs none of them.
                await DrainHeadersAsync(clientStream, cancel);

                upstream = upstreamResolver();
                if (upstream == null)
                {
                    await RejectAsync(clientStream, 502, "No SOCKS5 profile is active", cancel);
                    return;
                }

                if (!string.Equals(method, "CONNECT", StringComparison.OrdinalIgnoreCase))
                {
                    // The game client reaches the auth server over HTTPS, so CONNECT is the only
                    // verb it needs. Plain absolute-form HTTP is refused rather than half-implemented.
                    await RejectAsync(clientStream, 405, "Only CONNECT is supported", cancel);
                    return;
                }

                if (target == null)
                {
                    await RejectAsync(clientStream, 400, "Malformed CONNECT request", cancel);
                    return;
                }

                tunnel = await Socks5ConnectAsync(upstream, target, cancel);
                var ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                await clientStream.WriteAsync(ok, cancel);
                await RelayAsync(tunnel, clientStream, cancel);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "SOCKS5 bridge connection to {Upstream} failed", $"{upstream?.Host}:{upstream?.Port}");
            }
            finally
            {
                tunnel?.Dispose();
            }
        }
    }

    private static async Task<Socks5ProxyStream> Socks5ConnectAsync(Socks5Proxy upstream, DnsEndPoint target, CancellationToken cancel)
        => await Socks5Tunnel.ConnectAsync(upstream, target, cancel);

    /// <summary>
    /// Copies bytes in both directions until either side closes. The linked source is cancelled so
    /// the surviving copy stops too, otherwise a half-open tunnel leaks a task per connection.
    /// </summary>
    private static async Task RelayAsync(Socks5ProxyStream tunnel, NetworkStream client, CancellationToken cancel)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var token = linked.Token;

        var toClient = tunnel.CopyToAsync(client, token);   // target -> client
        var toTarget = client.CopyToAsync(tunnel, token);   // client -> target

        await Task.WhenAny(toClient, toTarget);
        linked.Cancel();

        try { await Task.WhenAll(toClient, toTarget); }
        catch (OperationCanceledException) { }
        catch (IOException) { }
    }

    private static async Task<(string Method, DnsEndPoint? Target)> ReadRequestLineAsync(
        NetworkStream stream, CancellationToken cancel)
    {
        var line = await ReadLineAsync(stream, cancel);
        if (line == null) return ("", null);

        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !string.Equals(parts[0], "CONNECT", StringComparison.OrdinalIgnoreCase))
            return (parts.Length == 0 ? "" : parts[0], null);

        var target = ParseAuthority(parts[1], defaultPort: 443);
        return (parts[0], target);
    }

    private static DnsEndPoint? ParseAuthority(string authority, int defaultPort)
    {
        // IPv6 literals arrive bracketed: [::1]:1080
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            if (close < 0) return null;
            var host = authority[1..close];
            var rest = authority[(close + 1)..];
            var port = rest.StartsWith(':') && int.TryParse(rest[1..], out var p) ? p : defaultPort;
            return new DnsEndPoint(host, port);
        }

        var idx = authority.LastIndexOf(':');
        if (idx < 0) return new DnsEndPoint(authority, defaultPort);
        return int.TryParse(authority[(idx + 1)..], out var parsed)
            ? new DnsEndPoint(authority[..idx], parsed)
            : null;
    }

    private static async Task DrainHeadersAsync(NetworkStream stream, CancellationToken cancel)
    {
        while (true)
        {
            var line = await ReadLineAsync(stream, cancel);
            if (line == null || line.Length == 0) return;
        }
    }

    private static async Task<string?> ReadLineAsync(NetworkStream stream, CancellationToken cancel)
    {
        var buffer = new byte[1];
        var sb = new StringBuilder(128);
        var sawCr = false;

        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancel);
            if (read == 0) return sb.Length == 0 ? null : sb.ToString();

            if (buffer[0] == (byte)'\r') { sawCr = true; continue; }
            if (buffer[0] == (byte)'\n') return sb.ToString();

            if (sawCr) { sb.Append('\r'); sawCr = false; }
            sb.Append((char)buffer[0]);

            if (sb.Length > 8192) return null; // request line / header is absurdly long
        }
    }

    private static async Task RejectAsync(NetworkStream stream, int code, string text, CancellationToken cancel)
    {
        var body = Encoding.ASCII.GetBytes($"{code} {text}\r\n");
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {text}\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\n\r\n");
        await stream.WriteAsync(head, cancel);
        await stream.WriteAsync(body, cancel);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _listener?.Stop();
            _listener = null;
            ProxyUri = null;
            var loop = _acceptLoop;
            _acceptLoop = null;
            _cts?.Dispose();
            _cts = null;
            try { loop?.GetAwaiter().GetResult(); } catch { /* shutdown races are expected */ }
        }
    }
}
