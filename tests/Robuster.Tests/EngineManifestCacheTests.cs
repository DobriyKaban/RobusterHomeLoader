using Robuster.Engine;
using Xunit;

namespace Robuster.Tests;

/// <summary>
/// The manifest cache is what removes the launcher's own part of the "eternal loading": on this
/// machine the CDN manifest request measured 8.2 s, 16.3 s and 30 s+ (cancelled by the player) on
/// three consecutive clicks on the same station, every one of which could have been answered from
/// the engines folder that already held the file.
/// </summary>
public sealed class EngineManifestCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"robuster-manifest-{Guid.NewGuid():N}");
    private readonly string _engines;

    public EngineManifestCacheTests()
    {
        _engines = Path.Combine(_directory, "engines");
        Directory.CreateDirectory(_engines);
    }

    private static RobustBuildsManifest DeadSpaceManifest() => new()
    {
        // The real answer f2 gave on 2026-12-17: engine 297.0.1, redirected by the CDN to 297.0.2.
        ["297.0.1"] = new RobustBuildVersionData { RedirectVersion = "297.0.2" },
        ["297.0.2"] = new RobustBuildVersionData
        {
            Platforms = new Dictionary<string, RobustBuildPlatformData>
            {
                ["win-x64"] = new() { Url = "https://robust-builds.cdn.spacestation14.com/297.0.2/win-x64/Robust.Client.zip", Sha256 = "aa", Sig = "bb" }
            }
        },
        ["291.0.4"] = new RobustBuildVersionData { RedirectVersion = "291.0.6" },
        ["291.0.6"] = new RobustBuildVersionData(),
        // A version that redirects in a circle must not hang the launcher.
        ["loop.a"] = new RobustBuildVersionData { RedirectVersion = "loop.b" },
        ["loop.b"] = new RobustBuildVersionData { RedirectVersion = "loop.a" }
    };

    private void Install(string version)
    {
        File.WriteAllText(Path.Combine(_engines, $"{version}.zip"), "engine");
        File.WriteAllText(Path.Combine(_engines, $"{version}.sig"), "sig\n");
    }

    [Fact]
    public void Cached_manifest_answers_a_redirected_version_without_the_cdn()
    {
        Install("297.0.2");

        Assert.True(EngineManifestCache.ResolvesLocally(
            DeadSpaceManifest(), "297.0.1", _engines, out var resolved, out var zip, out var sig));

        Assert.Equal("297.0.2", resolved);
        Assert.Equal(Path.Combine(_engines, "297.0.2.zip"), zip);
        Assert.Equal(Path.Combine(_engines, "297.0.2.sig"), sig);
    }

    [Fact]
    public async Task Cache_is_not_used_when_the_engine_is_not_on_disk()
    {
        // Nothing installed: the launcher must go to the CDN and download, not report a missing file
        // as if it had an engine.
        Assert.False(EngineManifestCache.ResolvesLocally(
            DeadSpaceManifest(), "297.0.1", _engines, out _, out _, out _));

        // Only the zip, no signature: an incomplete install is not a cached engine.
        await File.WriteAllTextAsync(Path.Combine(_engines, "297.0.2.zip"), "engine");
        Assert.False(EngineManifestCache.ResolvesLocally(
            DeadSpaceManifest(), "297.0.1", _engines, out _, out _, out _));
    }

    [Fact]
    public void Unknown_version_does_not_resolve()
    {
        Install("297.0.2");
        Assert.False(EngineManifestCache.ResolvesLocally(
            DeadSpaceManifest(), "404.0.0", _engines, out _, out _, out _));
        Assert.False(EngineManifestCache.ResolvesLocally(
            null, "297.0.1", _engines, out _, out _, out _));
    }

    [Fact]
    public void Redirect_cycle_terminates()
    {
        Install("loop.a");
        Install("loop.b");

        Assert.True(EngineManifestCache.ResolvesLocally(
            DeadSpaceManifest(), "loop.a", _engines, out var resolved, out _, out _));

        // The walk stops at the first repeated version instead of spinning forever, and reports the
        // engine it landed on.
        Assert.Equal("loop.b", resolved);
    }

    [Fact]
    public async Task Round_trip_survives_a_process_restart_and_tolerates_garbage()
    {
        var path = Path.Combine(_directory, "robust_build_manifest.json");
        Assert.Null(await EngineManifestCache.ReadAsync(path));

        await EngineManifestCache.WriteAsync(path, DeadSpaceManifest());
        var read = await EngineManifestCache.ReadAsync(path);

        Assert.NotNull(read);
        Assert.Equal(6, read!.Count);
        Assert.Equal("297.0.2", read["297.0.1"].RedirectVersion);
        Assert.Equal("https://robust-builds.cdn.spacestation14.com/297.0.2/win-x64/Robust.Client.zip", read["297.0.2"].Platforms!["win-x64"].Url);

        // A truncated write must read as "no cache", not as an exception during a launch.
        await File.WriteAllTextAsync(path, "{ \"297.0.1\": ");
        Assert.Null(await EngineManifestCache.ReadAsync(path));
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, true); } catch { /* the OS will collect it */ }
    }
}
