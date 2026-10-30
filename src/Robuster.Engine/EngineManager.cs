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

    public async Task<RobustBuildsManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
    {
        if (_cachedManifest != null) return _cachedManifest;

        foreach (var cdnUrl in Constants.RobustBuildsUrls)
        {
            try
            {
                var url = $"{cdnUrl.TrimEnd('/')}/manifest.json";
                _logger.Information("Fetching engine manifest from {Url}", url);

                var manifest = await _httpClient.GetFromJsonAsync<RobustBuildsManifest>(url, LauncherHttp.JsonOptions, cancellationToken);
                if (manifest is { Count: > 0 })
                {
                    _cachedManifest = manifest;
                    return manifest;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Warning(ex, "Failed to fetch engine manifest from {CdnUrl}, trying fallback...", cdnUrl);
            }
        }

        return null;
    }

    public async Task<(string EngineZipPath, string Signature)> EnsureEngineInstalledAsync(
        string engineVersion,
        IProgress<float>? progress = null,
        CancellationToken cancellationToken = default)
    {
        LauncherPaths.EnsureDirectories();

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
