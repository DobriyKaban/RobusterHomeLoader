using System.Text.Json;
using Robuster.Core;
using Robuster.Core.Paths;

namespace Robuster.Engine;

/// <summary>
/// The Robust CDN manifest, remembered on disk.
///
/// The manifest is a ~1.6 MB document listing every engine version ever published, and on a route
/// where the CDN is slow or reset by SNI it costs the launcher between 8 and 30 seconds — spent
/// showing "Загружаем Robust…" with a spinner that never moves, before any file is even downloaded.
/// Almost every launch does not need it at all: the requested version resolves through a redirect
/// chain to an engine zip that is already sitting in the local engines folder. Reading a kilobyte
/// of local JSON instead of downloading megabytes removes that wait entirely, and it removes it
/// honestly, because the answer it produces is the same one the network would have given.
///
/// Engines are immutable — a version's URL, SHA256 and signature never change once published — so
/// the cache never needs to expire for correctness. It only needs to be re-fetched when it cannot
/// answer the question being asked, which is what <see cref="ResolvesLocally"/> reports.
/// </summary>
public static class EngineManifestCache
{
    public static string FileName => "robust_build_manifest.json";

    public static string DefaultPath => Path.Combine(LauncherPaths.DirEngines, FileName);

    /// <summary>The cached manifest, or null when there is none or it cannot be parsed.</summary>
    public static async Task<RobustBuildsManifest?> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(path)) return null;

            var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            return JsonSerializer.Deserialize<RobustBuildsManifest>(bytes, LauncherHttp.JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A torn or unreadable cache is not an error the player can act on; it only means the
            // launcher has to ask the CDN again.
            _ = ex;
            return null;
        }
    }

    /// <summary>
    /// Persist a freshly fetched manifest. Failures are swallowed by design: the cache is an
    /// optimisation, and a read-only or full disk must not turn a working launch into an error.
    /// </summary>
    public static async Task WriteAsync(string path, RobustBuildsManifest manifest, CancellationToken cancellationToken = default)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            await File.WriteAllBytesAsync(
                temp,
                JsonSerializer.SerializeToUtf8Bytes(manifest, LauncherHttp.JsonOptions),
                cancellationToken);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex;
        }
    }

    /// <summary>
    /// Whether the cached manifest can answer "which engine do I need for this server" without any
    /// network request: it resolves the requested version through the redirect chain, and that
    /// resolved engine's zip and signature are already on disk.
    /// </summary>
    public static bool ResolvesLocally(
        RobustBuildsManifest? manifest,
        string requestedVersion,
        string enginesDirectory,
        out string resolvedVersion,
        out string zipPath,
        out string signaturePath)
    {
        resolvedVersion = requestedVersion;
        zipPath = "";
        signaturePath = "";

        if (manifest == null || !manifest.TryGetValue(requestedVersion, out var data)) return false;

        // Follow the redirect chain exactly as EngineManager does; a cycle would loop forever, so
        // the walk is bounded by the number of entries in the manifest.
        var seen = new HashSet<string>(StringComparer.Ordinal) { requestedVersion };
        resolvedVersion = requestedVersion;
        while (!string.IsNullOrEmpty(data.RedirectVersion) &&
               manifest.TryGetValue(data.RedirectVersion, out var next) &&
               seen.Add(data.RedirectVersion))
        {
            resolvedVersion = data.RedirectVersion;
            data = next;
        }

        zipPath = Path.Combine(enginesDirectory, $"{resolvedVersion}.zip");
        signaturePath = Path.Combine(enginesDirectory, $"{resolvedVersion}.sig");
        return File.Exists(zipPath) && File.Exists(signaturePath);
    }
}
