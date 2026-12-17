using System.Net;
using System.Net.Sockets;
using System.Text;
using Robuster.Core;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;
using Xunit;

namespace Robuster.Tests;

public sealed class ProxyTests
{
    [Fact]
    public void Config_RoundTripsThroughStorageString()
    {
        var config = new ProxyConfig
        {
            Enabled = true,
            Kind = ProxyKind.Socks5,
            Host = "127.0.0.1",
            Port = 1080,
            Username = "user",
            Password = "secret"
        };

        var restored = ProxyConfig.FromStorageString(config.ToStorageString());

        Assert.NotNull(restored);
        Assert.True(restored!.Enabled);
        Assert.Equal(ProxyKind.Socks5, restored.Kind);
        Assert.Equal("127.0.0.1", restored.Host);
        Assert.Equal(1080, restored.Port);
        Assert.Equal("user", restored.Username);
        Assert.Equal("secret", restored.Password);
    }

    [Fact]
    public void Config_BuildsHttpAndSocksUris()
    {
        var http = new ProxyConfig { Host = "proxy.example.com", Port = 8080 };
        var socks = new ProxyConfig { Kind = ProxyKind.Socks5, Host = "127.0.0.1", Port = 1080 };

        Assert.Equal("http://proxy.example.com:8080/", http.BuildUri().ToString());
        Assert.Equal("socks5://127.0.0.1:1080/", socks.BuildUri().ToString());
    }

    [Fact]
    public void Config_RejectsInvalidHostAndPort()
    {
        Assert.False(new ProxyConfig { Host = "", Port = 8080 }.IsComplete);
        Assert.False(new ProxyConfig { Host = "proxy.example.com", Port = 0 }.IsComplete);
        Assert.False(new ProxyConfig { Host = "proxy.example.com", Port = 70000 }.IsComplete);
        Assert.True(new ProxyConfig { Host = "proxy.example.com", Port = 8080 }.IsComplete);
    }

    [Fact]
    public async Task DynamicProxy_ReadsCurrentSettings()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-proxy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var database = new DatabaseService(Path.Combine(directory, "launcher.db"));
        await database.InitializeAsync();
        var service = new ProxySettingsService(new ConfigRepository(database));
        var proxy = new DynamicWebProxy(service);
        var target = new Uri("https://example.com/");

        // A machine that has the official launcher is not a clean slate: on first run this service
        // adopts the official launcher's selected proxy profile, which is the designed behaviour
        // and not what this test is about. Start from an explicitly disabled profile.
        await service.DisableAsync();

        Assert.True(proxy.IsBypassed(target));
        Assert.Null(proxy.GetProxy(target));

        await service.SaveAsync(new ProxyConfig
        {
            Enabled = true,
            Kind = ProxyKind.Http,
            Host = "127.0.0.1",
            Port = 8080,
            Username = "user",
            Password = "pass"
        });

        Assert.False(proxy.IsBypassed(target));
        Assert.Equal("http://127.0.0.1:8080/", proxy.GetProxy(target)!.ToString());
        Assert.IsType<NetworkCredential>(proxy.Credentials);

        await service.DisableAsync();
        Assert.True(proxy.IsBypassed(target));
        Assert.Null(proxy.GetProxy(target));
        Assert.Null(proxy.Credentials);
    }

    [Fact]
    public async Task Proxy_IsUsedByHttpClient()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var requestLineTask = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync() ?? "";
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync())) { }
                var response = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Length: 7\r\nConnection: close\r\n\r\nproxied");
                await stream.WriteAsync(response);
                await stream.FlushAsync();
                return requestLine;
            });

            var directory = Path.Combine(Path.GetTempPath(), $"robuster-proxy-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            var database = new DatabaseService(Path.Combine(directory, "launcher.db"));
            await database.InitializeAsync();
            var service = new ProxySettingsService(new ConfigRepository(database));
            await service.SaveAsync(new ProxyConfig
            {
                Enabled = true,
                Kind = ProxyKind.Http,
                Host = "127.0.0.1",
                Port = port
            });

            using var client = LauncherHttp.CreateClient(TimeSpan.FromSeconds(10), new DynamicWebProxy(service));
            var body = await client.GetStringAsync("http://example.com/test");

            Assert.Equal("proxied", body);
            Assert.Contains("http://example.com/test", await requestLineTask);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Service_LoadsSavedSettings()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-proxy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var database = new DatabaseService(Path.Combine(directory, "launcher.db"));
        await database.InitializeAsync();
        var config = new ConfigRepository(database);

        var first = new ProxySettingsService(config);
        await first.SaveAsync(new ProxyConfig { Enabled = true, Host = "10.0.0.1", Port = 3128, Kind = ProxyKind.Socks5 });

        var second = new ProxySettingsService(config);
        Assert.True(second.Current.Enabled);
        Assert.Equal("10.0.0.1", second.Current.Host);
        Assert.Equal(3128, second.Current.Port);
        Assert.Equal(ProxyKind.Socks5, second.Current.Kind);
    }
}