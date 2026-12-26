using System.Text.Json;
using Robuster.Core.Hub;
using Robuster.Modding;
using Xunit;

namespace Robuster.Tests;

public class HubApiTests
{
    [Theory]
    [InlineData("ss14://server.ss14.io:1212", "http://server.ss14.io:1212/")]
    [InlineData("ss14s://secure.ss14.io:1212", "https://secure.ss14.io:1212/")]
    [InlineData("127.0.0.1:1212", "http://127.0.0.1:1212/")]
    public void ParseSs14ToHttp_Parses_Correctly(string input, string expected)
    {
        var uri = HubApiClient.ParseSs14ToHttp(input);
        Assert.NotNull(uri);
        Assert.Equal(expected, uri.ToString());
    }

    [Fact]
    public void FixupBuildDownloadUrl_Populates_Acz_Urls_When_Server_Returns_Empty_Strings()
    {
        const string json = """
        {
          "connect_address": "",
          "auth": { "mode": "Required", "public_key": "ZLVYmMF/lD44L0kHd1U0WMe1ackYnca7RrZ+WJh6Vi8=" },
          "build": {
            "engine_version": "299.3.0",
            "fork_id": "custom",
            "version": "FAA46BF4BC693C44D3CE26DB08A0C23F1AFF117C2E136D6BC8F0324F23D17F60",
            "download_url": "",
            "manifest_download_url": "",
            "manifest_url": "",
            "acz": true,
            "hash": "",
            "manifest_hash": "FAA46BF4BC693C44D3CE26DB08A0C23F1AFF117C2E136D6BC8F0324F23D17F60"
          },
          "desc": "Just another server, don't mind me!"
        }
        """;

        var info = JsonSerializer.Deserialize<ServerInfo>(json, Robuster.Core.LauncherHttp.JsonOptions);
        Assert.NotNull(info);

        HubApiClient.FixupBuildDownloadUrl(info, "localhost");

        Assert.NotNull(info.Build);
        Assert.Equal("http://localhost:1212/manifest.txt", info.Build.ManifestUrl);
        Assert.Equal("http://localhost:1212/download", info.Build.ManifestDownloadUrl);
        Assert.Equal("http://localhost:1212/client.zip", info.Build.DownloadUrl);
    }

    [Fact]
    public async Task EnsureContentDownloadedAsync_Acz_Does_Not_Mask_Manifest_Error_With_ClientZip_404()
    {
        var requestedUrls = new List<string>();
        var handler = new StubHttpHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            requestedUrls.Add(url);
            if (url.EndsWith("/manifest.txt", StringComparison.Ordinal))
                return new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError);
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        var manager = new Robuster.Engine.ContentManager(httpClient);
        var build = new ServerBuildInformation(
            "299.3.0",
            "custom",
            "1",
            "http://localhost:1212/client.zip",
            "http://localhost:1212/manifest.txt",
            "http://localhost:1212/download",
            "",
            "FAA46BF4BC693C44D3CE26DB08A0C23F1AFF117C2E136D6BC8F0324F23D17F60",
            true);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => manager.EnsureContentDownloadedAsync(build));
        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.DoesNotContain(requestedUrls, url => url.EndsWith("/client.zip", StringComparison.Ordinal));
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    [Fact]
    public async Task Can_Fetch_Live_Hub_Servers()
    {
        var client = new HubApiClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var servers = await client.GetHubServersAsync(cts.Token);
            Assert.NotNull(servers);
            if (servers.Count > 0)
            {
                Assert.False(string.IsNullOrEmpty(servers[0].Name));
                Assert.False(string.IsNullOrEmpty(servers[0].Address));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [Fact]
    public async Task Can_Query_Server_Info_Successfully()
    {
        var client = new HubApiClient();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var servers = await client.GetHubServersAsync(cts.Token);
            if (servers.Count == 0) return;

            var first = servers[0];
            var (info, ping) = await client.QueryServerInfoAsync(first.Address, cts.Token);
            if (info != null)
            {
                Assert.NotNull(info.Build);
                Assert.False(string.IsNullOrEmpty(info.Build.EngineVersion));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or TimeoutException)
        {
            // Tolerate external public hub connectivity fluctuations in CI / offline runs
        }
    }

    [Fact]
    public async Task Can_Fetch_Engine_Manifest_And_Find_Version()
    {
        var engineManager = new Robuster.Engine.EngineManager();
        var manifest = await engineManager.GetManifestAsync();
        Assert.NotNull(manifest);
        Assert.True(manifest.Count > 0, "Manifest should have versions");
        var firstVersion = manifest.Keys.FirstOrDefault();
        Assert.False(string.IsNullOrEmpty(firstVersion), "Manifest should contain at least one valid engine version");
    }
}

public class ResourcePackTests
{
    [Fact]
    public void BuildCanonicalFileMap_Indexes_Files_Properly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"robuster_pack_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "Textures", "Objects"));
        var testFile = Path.Combine(tempDir, "Textures", "Objects", "crowbar.rsi");
        File.WriteAllText(testFile, "test");

        try
        {
            var pack = new ResourcePack
            {
                Id = "testpack",
                Name = "Test Pack",
                DirectoryPath = tempDir,
                Priority = 0,
                IsEnabled = true
            };

            var map = ResourcePackManager.BuildCanonicalFileMap([pack]);
            Assert.True(map.ContainsKey("/textures/objects/crowbar.rsi"));
            Assert.Equal(testFile, map["/textures/objects/crowbar.rsi"]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
