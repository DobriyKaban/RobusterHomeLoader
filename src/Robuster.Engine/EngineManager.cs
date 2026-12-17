using System.Net.Http.Json;
using Robuster.Core;
using Robuster.Core.Paths;
using Serilog;

namespace Robuster.Engine;

public class EngineManager(HttpClient? httpClient = null)
{
    private readonly HttpClient _httpClient = httpClient ?? new HttpClient(LauncherHttp.CreateHandler()) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly ILogger _logger = Log.ForContext<EngineManager>();
    private RobustBuildsManifest? _cachedManifest;

    /// <summary>
    /// Per-attempt budget for the manifest request. Without it the shared client's 30-second
    /// timeout governs, and because the CDN is tried twice (primary, then fallback) a stalled route
    /// can hold the launcher for a minute on "Загружаем Robust…" before it reports anything.
    /// </summary>
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(12);

    private string ManifestCachePath => EngineManifestCache.DefaultPath;

    public async Task<RobustBuildsManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
    {
        if (_cachedManifest != null) return _cachedManifest;

        foreach (var cdnUrl in Constants.RobustBuildsUrls)
        {
            try
            {
                var url = $"{cdnUrl.TrimEnd('/')}/manifest.json";
                _logger.Information("Fetching engine manifest from {Url}", url);

                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(AttemptTimeout);

                var manifest = await _httpClient.GetFromJsonAsync<RobustBuildsManifest>(url, LauncherHttp.JsonOptions, attempt.Token);
                if (manifest is { Count: > 0 })
                {
                    _cachedManifest = manifest;
                    await EngineManifestCache.WriteAsync(ManifestCachePath, manifest, cancellationToken);
                    return manifest;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.Warning("Engine manifest from {CdnUrl} did not answer within {Timeout}s, trying fallback...", cdnUrl, AttemptTimeout.TotalSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Warning(ex, "Failed to fetch engine manifest from {CdnUrl}, trying fallback...", cdnUrl);
            }
        }

        // The CDN is unreachable. A cached copy is still a correct answer for a version we already
        // have on disk, and it is a better answer than failing the launch outright.
        _cachedManifest = await EngineManifestCache.ReadAsync(ManifestCachePath, cancellationToken);
        return _cachedManifest;
    }

    public async Task<(string EngineZipPath, string Signature)> EnsureEngineInstalledAsync(
        string engineVersion,
        IProgress<float>? progress = null,
        CancellationToken cancellationToken = default)
    {
        LauncherPaths.EnsureDirectories();

        // The common case: the server asks for an engine version that redirects to one this machine
        // already has. That answer lives in a 1.6 MB CDN document which, on a route where the CDN is
        // reset by SNI, costs 8-30 seconds to fetch — time the player spends watching a spinner that
        // cannot move, before anything is downloaded. The cached manifest answers it in a millisecond
        // and identically, so the request is skipped rather than deferred.
        var cachePath = ManifestCachePath;
        var cached = await EngineManifestCache.ReadAsync(cachePath, cancellationToken);
        if (EngineManifestCache.ResolvesLocally(cached, engineVersion, LauncherPaths.DirEngines, out var localVersion, out var localZip, out var localSig))
        {
            var savedSignature = await File.ReadAllTextAsync(localSig, cancellationToken);
            _logger.Information(
                "Engine {Requested} resolves to {Resolved} from the cached manifest and is present locally — no CDN request",
                engineVersion, localVersion);
            return (localZip, savedSignature.Trim());
        }

        var manifest = await GetManifestAsync(cancellationToken);
        if (manifest == null || !manifest.TryGetValue(engineVersion, out var versionData))
            throw new InvalidOperationException($"Engine version '{engineVersion}' not found in Robust CDN manifest.");

        var resolvedVersion = engineVersion;
        while (!string.IsNullOrEmpty(versionData.RedirectVersion) && manifest.TryGetValue(versionData.RedirectVersion, out var next))
        {
            _logger.Information("Engine version {From} is redirected to {To}", resolvedVersion, versionData.RedirectVersion);
            resolvedVersion = versionData.RedirectVersion;
            versionData = next;
        }

        var zipPath = Path.Combine(LauncherPaths.DirEngines, $"{resolvedVersion}.zip");
        var sigPath = Path.Combine(LauncherPaths.DirEngines, $"{resolvedVersion}.sig");

        if (File.Exists(zipPath) && File.Exists(sigPath))
        {
            var savedSig = await File.ReadAllTextAsync(sigPath, cancellationToken);
            _logger.Information("Engine {Version} already present locally.", resolvedVersion);
            return (zipPath, savedSig.Trim());
        }

        var platform = PlatformHelper.GetCurrentPlatform();
        if (versionData.Platforms == null || !versionData.Platforms.TryGetValue(platform, out var platformData))
            throw new PlatformNotSupportedException($"Platform '{platform}' not supported by engine version '{resolvedVersion}'.");

        _logger.Information("Downloading engine {Version} for {Platform} from {Url}", resolvedVersion, platform, platformData.Url);

        using var response = await _httpClient.GetAsync(platformData.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        var tempFile = Path.Combine(LauncherPaths.DirEngines, $"{resolvedVersion}.tmp");

        await using (var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            await contentStream.CopyToWithProgressAsync(fileStream, totalBytes, progress, cancellationToken);
            fileStream.Position = 0;

            if (!string.IsNullOrEmpty(platformData.Sha256) && !EngineSignatureVerifier.VerifySha256(fileStream, platformData.Sha256))
                throw new InvalidDataException($"SHA256 mismatch for downloaded engine {resolvedVersion}!");

            if (!versionData.Insecure && !string.IsNullOrEmpty(platformData.Sig) &&
                !EngineSignatureVerifier.VerifySignature(fileStream, platformData.Sig, LauncherPaths.PathPublicKey))
                throw new InvalidDataException($"Ed25519 signature check failed for engine {resolvedVersion}!");
        }

        File.Move(tempFile, zipPath, overwrite: true);
        await File.WriteAllTextAsync(sigPath, platformData.Sig, cancellationToken);

        _logger.Information("Successfully installed engine {Version} at {Path}", resolvedVersion, zipPath);
        return (zipPath, platformData.Sig);
    }
}
