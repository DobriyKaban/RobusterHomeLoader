using Robuster.Core.Paths;
using Robuster.Engine;
using Xunit;

namespace Robuster.Tests;

public class EnginePipelineTests
{
    [Fact]
    public async Task Can_Download_And_Verify_Engine()
    {
        LauncherPaths.EnsureDirectories();
        var engineManager = new EngineManager();

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var manifest = await engineManager.GetManifestAsync(cts.Token);
        var targetVersion = manifest.Keys.FirstOrDefault(k => !string.IsNullOrEmpty(k)) ?? "277.0.0";
        var (zipPath, sig) = await engineManager.EnsureEngineInstalledAsync(targetVersion, null, cts.Token);

        Assert.True(File.Exists(zipPath), $"Engine zip should exist at {zipPath}");
        Assert.False(string.IsNullOrEmpty(sig), "Signature should not be empty");

        var sigPath = Path.ChangeExtension(zipPath, ".sig");
        Assert.True(File.Exists(sigPath), $"Engine sig should exist at {sigPath}");
    }

    [Fact]
    public void Can_Locate_Loader_Executable()
    {
        var loaderPath = GameLauncher.FindLoaderExecutable();
        Assert.False(string.IsNullOrEmpty(loaderPath), "Robuster.Loader path should not be null or empty");
        Assert.True(File.Exists(loaderPath), $"Robuster.Loader executable should exist at '{loaderPath}'");
    }

    [Fact]
    public async Task Can_Download_And_Ingest_Content()
    {
        LauncherPaths.EnsureDirectories();
        var contentManager = new ContentManager();

        // Create a mock client zip
        var tempZip = Path.Combine(Path.GetTempPath(), $"test_client_{Guid.NewGuid():N}.zip");
        try
        {
            using (var archive = System.IO.Compression.ZipFile.Open(tempZip, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("Robust.Client.dll");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("Dummy content for unit test");
            }

            // Ingest using file URI
            var fileUri = new Uri(tempZip).ToString();
            var (versionId, localZip) = await contentManager.EnsureContentDownloadedAsync(
                fileUri,
                "277.0.0",
                "testfork",
                "v1.0.0");

            Assert.True(versionId > 0, "VersionId should be positive in content database");

            // Verify content in DB directly
            await using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={LauncherPaths.PathContentDb};Mode=ReadOnly;");
            await conn.OpenAsync();

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT c.Data FROM Content c
                JOIN ContentManifest cm ON cm.ContentId = c.Id
                WHERE cm.VersionId = @VersionId AND cm.Path = 'Robust.Client.dll'
                """;
            cmd.Parameters.AddWithValue("@VersionId", versionId);
            var blobObj = await cmd.ExecuteScalarAsync();
            Assert.NotNull(blobObj);
            var blobBytes = (byte[])blobObj;
            var text = System.Text.Encoding.UTF8.GetString(blobBytes);
            Assert.Equal("Dummy content for unit test", text);

            // Re-ingest should return cached versionId
            var (cachedVersionId, _) = await contentManager.EnsureContentDownloadedAsync(
                fileUri,
                "277.0.0",
                "testfork",
                "v1.0.0");
            Assert.Equal(versionId, cachedVersionId);
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
        }
    }

    [Fact]
    public async Task Can_Download_And_Ingest_Manifest_Content_Live()
    {
        LauncherPaths.EnsureDirectories();
        var hubClient = new Robuster.Core.Hub.HubApiClient();
        var (serverInfo, _) = await hubClient.QueryServerInfoAsync("ss14s://server.ss14.org/spectral/");

        if (serverInfo?.Build == null || string.IsNullOrEmpty(serverInfo.Build.ManifestUrl))
            return;

        var contentManager = new ContentManager();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        long versionId;
        try
        {
            (versionId, _) = await contentManager.EnsureContentDownloadedAsync(serverInfo.Build, null, cts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or TimeoutException)
        {
            return;
        }
        Assert.True(versionId > 0, "VersionId must be positive");

        await using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={LauncherPaths.PathContentDb};Mode=ReadOnly;");
        await conn.OpenAsync(cts.Token);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM ContentManifest WHERE VersionId = @VersionId;";
        cmd.Parameters.AddWithValue("@VersionId", versionId);
        var count = (long)(await cmd.ExecuteScalarAsync(cts.Token))!;
        Assert.True(count > 0, "Manifest entries must be populated in content.db");

        var (cachedId, _) = await contentManager.EnsureContentDownloadedAsync(serverInfo.Build, null, cts.Token);
        Assert.Equal(versionId, cachedId);
    }

    [Fact]
    public void ResolveAuthServerUrl_Ends_With_Slash()
    {
        var url = GameLauncher.ResolveAuthServerUrl();
        Assert.EndsWith("/", url);
        Assert.Equal("https://auth.spacestation14.com/", url);
    }

    [Fact]
    public void ResolveConnectAddress_Resolves_Fallback_Udp_Uri()
    {
        Assert.Equal("udp://custom.example:7777/", GameLauncher.ResolveConnectAddress("udp://custom.example:7777/", "ss14s://spacestories.club/core"));
        Assert.Equal("udp://spacestories.club:1212/", GameLauncher.ResolveConnectAddress("", "ss14s://spacestories.club/core"));
        Assert.Equal("udp://spacestories.club:2121/", GameLauncher.ResolveConnectAddress(null, "ss14://spacestories.club:2121/sector"));
    }
}
