using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

// Quick connectivity test using the same SSL-fixed handler as the launcher

var handler = new SocketsHttpHandler
{
    ConnectCallback = async (context, ct) =>
    {
        var ep = context.DnsEndPoint;
        var addrs = await Dns.GetHostAddressesAsync(ep.Host, ct);
        foreach (var a in addrs.OrderByDescending(x => x.AddressFamily == AddressFamily.InterNetwork))
        {
            try
            {
                var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await s.ConnectAsync(a, ep.Port, ct);
                return new NetworkStream(s, ownsSocket: true);
            }
            catch { }
        }
        throw new Exception($"Cannot connect to {ep.Host}:{ep.Port}");
    },
    SslOptions = new SslClientAuthenticationOptions
    {
        CertificateRevocationCheckMode = X509RevocationMode.NoCheck
    }
};

using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

Console.WriteLine("=== ROBUSTER HOME LOADER — API CONNECTIVITY TEST ===\n");

// Test 1: Auth server
Console.Write("[1/3] Auth server (auth.spacestation14.com)... ");
try
{
    var resp = await http.GetAsync("https://auth.spacestation14.com/api/auth/ping");
    Console.WriteLine(resp.IsSuccessStatusCode ? "OK (200)" : $"WARN ({(int)resp.StatusCode})");
}
catch (Exception ex) { Console.WriteLine($"FAIL: {ex.Message}"); }

// Test 2: Hub server list
Console.Write("[2/3] Hub server list (hub.spacestation14.com)... ");
try
{
    var json = await http.GetStringAsync("https://hub.spacestation14.com/api/servers");
    var servers = JsonSerializer.Deserialize<List<JsonElement>>(json, jsonOpts);
    Console.WriteLine($"OK — {servers?.Count ?? 0} servers found");
}
catch (Exception ex) { Console.WriteLine($"FAIL: {ex.Message}"); }

// Test 3: Builds CDN
Console.Write("[3/3] Builds CDN (robust-builds.cdn.spacestation14.com)... ");
try
{
    var json = await http.GetStringAsync("https://robust-builds.cdn.spacestation14.com/manifest.json");
    var manifest = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, jsonOpts);
    Console.WriteLine($"OK — {manifest?.Count ?? 0} engine versions");
}
catch (Exception ex) { Console.WriteLine($"FAIL: {ex.Message}"); }

Console.WriteLine("\n=== DONE ===");