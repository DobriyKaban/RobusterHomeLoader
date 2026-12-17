using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Robuster.Core.Proxy;

/// <summary>
/// The RFC 1928 (plus RFC 1929) client half of SOCKS5, shared by the launcher's own
/// <c>ConnectCallback</c> and the loopback bridge that serves the game client.
/// </summary>
public static class Socks5Tunnel
{
    /// <summary>
    /// Performs the full handshake and returns a stream already pointed at the target.
    /// The caller owns the returned stream.
    /// </summary>
    public static async Task<Socks5ProxyStream> ConnectAsync(
        Socks5Proxy proxy, DnsEndPoint target, CancellationToken cancel)
    {
        Socket? socket = null;
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(proxy.Host, cancel);
            if (addresses.Length == 0)
                throw new SocketException((int)SocketError.HostNotFound);

            socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(addresses, proxy.Port, cancel);

            var stream = new NetworkStream(socket, ownsSocket: true);

            await GreetAsync(stream, proxy, cancel);
            await RequestConnectAsync(stream, proxy, target, cancel);

            return new Socks5ProxyStream(stream, socket);
        }
        catch
        {
            socket?.Dispose();
            throw;
        }
    }

    private static async Task GreetAsync(NetworkStream stream, Socks5Proxy proxy, CancellationToken cancel)
    {
        var offersAuth = !string.IsNullOrEmpty(proxy.Username);
        var methods = offersAuth ? new byte[] { 0x00, 0x02 } : new byte[] { 0x00 };

        var greeting = new byte[2 + methods.Length];
        greeting[0] = 0x05;
        greeting[1] = (byte)methods.Length;
        methods.CopyTo(greeting, 2);
        await stream.WriteAsync(greeting, cancel);

        var reply = new byte[2];
        await ReadExactlyAsync(stream, reply, cancel);
        if (reply[0] != 0x05)
            throw new InvalidOperationException(
                $"SOCKS5 proxy {proxy.Host}:{proxy.Port} returned an invalid greeting version {reply[0]}.");
        if (reply[1] == 0xFF)
            throw new InvalidOperationException(
                $"SOCKS5 proxy {proxy.Host}:{proxy.Port} rejected every authentication method.");

        if (reply[1] != 0x02) return;

        if (!offersAuth)
            throw new InvalidOperationException(
                $"SOCKS5 proxy {proxy.Host}:{proxy.Port} requires a username and password, but the profile has none.");

        var user = Encoding.UTF8.GetBytes(proxy.Username!);
        var pass = Encoding.UTF8.GetBytes(proxy.Password ?? "");
        var auth = new byte[3 + user.Length + pass.Length];
        auth[0] = 0x01;
        auth[1] = (byte)user.Length;
        user.CopyTo(auth, 2);
        auth[2 + user.Length] = (byte)pass.Length;
        pass.CopyTo(auth, 3 + user.Length);
        await stream.WriteAsync(auth, cancel);

        var authReply = new byte[2];
        await ReadExactlyAsync(stream, authReply, cancel);
        if (authReply[1] != 0x00)
            throw new InvalidOperationException($"SOCKS5 proxy {proxy.Host}:{proxy.Port} rejected the credentials.");
    }

    private static async Task RequestConnectAsync(
        NetworkStream stream, Socks5Proxy proxy, DnsEndPoint target, CancellationToken cancel)
    {
        var addressField = EncodeAddress(target);

        var request = new byte[3 + addressField.Length + 2];
        request[0] = 0x05;   // version
        request[1] = 0x01;   // CONNECT
        request[2] = 0x00;   // reserved
        addressField.CopyTo(request, 3);
        request[^2] = (byte)(target.Port >> 8);
        request[^1] = (byte)(target.Port & 0xFF);
        await stream.WriteAsync(request, cancel);

        var header = new byte[4];
        await ReadExactlyAsync(stream, header, cancel);
        if (header[0] != 0x05)
            throw new InvalidOperationException($"SOCKS5 proxy returned an invalid reply version {header[0]}.");
        if (header[1] != 0x00)
            throw new InvalidOperationException(
                $"{DescribeStatus(header[1])} (target {target.Host}:{target.Port} through {proxy.Host}:{proxy.Port})");

        // Skip the bound address so the stream is positioned on the tunneled bytes.
        var bindLength = header[3] switch
        {
            0x01 => 4,
            0x04 => 16,
            0x03 => 1 + await ReadAddressLengthAsync(stream, cancel),
            _ => 0
        };

        if (bindLength > 0)
            await ReadExactlyAsync(stream, new byte[bindLength], cancel);
        await ReadExactlyAsync(stream, new byte[2], cancel); // bound port
    }

    private static byte[] EncodeAddress(DnsEndPoint target)
    {
        // IPv4 literal: send binary, saves bytes and avoids the proxy resolving it.
        if (IPAddress.TryParse(target.Host, out var ip))
        {
            var bytes = ip.GetAddressBytes();
            if (bytes.Length == 4)
            {
                var field = new byte[5];
                field[0] = 0x01;
                bytes.CopyTo(field, 1);
                return field;
            }
            if (bytes.Length == 16)
            {
                var field = new byte[17];
                field[0] = 0x04;
                bytes.CopyTo(field, 1);
                return field;
            }
        }

        var host = Encoding.ASCII.GetBytes(target.Host);
        if (host.Length > 255)
            throw new InvalidOperationException($"Host name '{target.Host}' is too long for the SOCKS5 protocol.");

        var domain = new byte[2 + host.Length];
        domain[0] = 0x03;
        domain[1] = (byte)host.Length;
        host.CopyTo(domain, 2);
        return domain;
    }

    private static async Task<int> ReadAddressLengthAsync(NetworkStream stream, CancellationToken cancel)
    {
        var one = new byte[1];
        await ReadExactlyAsync(stream, one, cancel);
        return one[0];
    }

    internal static async Task ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken cancel)
    {
        var written = 0;
        while (written < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[written..], cancel);
            if (read == 0)
                throw new EndOfStreamException("The SOCKS5 proxy closed the connection during the handshake.");
            written += read;
        }
    }

    public static string DescribeStatus(byte status) => status switch
    {
        0x01 => "SOCKS5: general SOCKS server failure",
        0x02 => "SOCKS5: connection not allowed by the proxy's rule set",
        0x03 => "SOCKS5: network unreachable through the proxy",
        0x04 => "SOCKS5: host unreachable through the proxy",
        0x05 => "SOCKS5: refused connection to the target",
        0x06 => "SOCKS5: TTL expired",
        0x07 => "SOCKS5: command not supported",
        0x08 => "SOCKS5: address type not supported",
        _ => $"SOCKS5: unknown status 0x{status:X2}"
    };
}

/// <summary>
/// A completed SOCKS5 tunnel: the stream is already aimed at the target host, and disposing it
/// closes the underlying socket as well.
/// </summary>
public sealed class Socks5ProxyStream : Stream
{
    private readonly NetworkStream _stream;
    private readonly Socket _socket;

    internal Socks5ProxyStream(NetworkStream stream, Socket socket)
    {
        _stream = stream;
        _socket = socket;
    }

    public override bool CanRead => _stream.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => _stream.CanWrite;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() => _stream.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => _stream.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) => _stream.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => _stream.Read(buffer);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => _stream.ReadAsync(buffer, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) => _stream.Write(buffer, offset, count);
    public override void Write(ReadOnlySpan<byte> buffer) => _stream.Write(buffer);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => _stream.WriteAsync(buffer, cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stream.Dispose();
            _socket.Dispose();
        }
        base.Dispose(disposing);
    }
}
