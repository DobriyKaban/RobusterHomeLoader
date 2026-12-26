using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Robuster.Core;
using Robuster.Core.Hub;
using Robuster.Core.Paths;
using Robuster.Engine.Content;
using Serilog;

namespace Robuster.Engine;

public enum ContentCompressionScheme : byte
{
    None = 0,
    Deflate = 1,
    ZStd = 2
}

public class ContentManager(HttpClient? httpClient = null, ContentDatabase? database = null)
{
    private readonly HttpClient _httpClient = httpClient ?? new HttpClient(LauncherHttp.CreateHandler()) { Timeout = TimeSpan.FromMinutes(2) };
    private readonly ContentDatabase _database = database ?? new ContentDatabase();
    private readonly ILogger _logger = Log.ForContext<ContentManager>();

    public Task InitializeAsync() => _database.InitializeAsync();

    public async Task<(long VersionId, string? LocalZipPath)> EnsureContentDownloadedAsync(
        ServerBuildInformation build,
        IProgress<float>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync();

        if (!string.IsNullOrWhiteSpace(build.ManifestUrl) &&
            !string.IsNullOrWhiteSpace(build.ManifestDownloadUrl) &&
            !string.IsNullOrWhiteSpace(build.ManifestHash))
        {
            try
            {
                return await DownloadManifestContentAsync(build, progress, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (build.Acz)
                    throw;

                _logger.Warning(ex, "Delta manifest download failed. Falling back to zip download...");
            }
        }

        var downloadUrl = build.DownloadUrl;
        if (string.IsNullOrEmpty(downloadUrl))
            throw new InvalidOperationException("No content download URL provided by server.");

        return await EnsureContentDownloadedAsync(downloadUrl, build.EngineVersion, build.ForkId, build.Version, progress, cancellationToken);
    }

    private async Task<(long VersionId, string? LocalZipPath)> DownloadManifestContentAsync(
        ServerBuildInformation build,
        IProgress<float>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var manifestHashBytes = Convert.FromHexString(build.ManifestHash!);

        var existingId = await _database.TryGetExistingVersionByHashAsync(manifestHashBytes, cancellationToken);
        if (existingId.HasValue)
        {
            _logger.Information("Content with matching manifest hash already present in DB (VersionId: {Id})", existingId.Value);
            return (existingId.Value, null);
        }

        _logger.Information("Fetching content manifest from {ManifestUrl}", build.ManifestUrl);
        using var manifestReq = new HttpRequestMessage(HttpMethod.Get, build.ManifestUrl);
        using var manifestResp = await _httpClient.SendAsync(manifestReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        manifestResp.EnsureSuccessStatusCode();

        await using var rawManifestStream = await manifestResp.Content.ReadAsStreamAsync(cancellationToken);
        var entries = await ManifestParser.ParseAndValidateAsync(rawManifestStream, manifestHashBytes, cancellationToken);

        _logger.Information("Manifest validated successfully ({Count} entries). Checking existing blobs...", entries.Count);

        var toDownload = await _database.GetMissingBlobIndicesAsync(entries, cancellationToken);
        _logger.Information("Missing {Count} of {Total} content blobs. Downloading...", toDownload.Count, entries.Count);

        if (toDownload.Count > 0)
        {
            var reqBody = new byte[toDownload.Count * 4];
            for (var i = 0; i < toDownload.Count; i++)
                BinaryPrimitives.WriteInt32LittleEndian(reqBody.AsSpan(i * 4, 4), toDownload[i]);

            using var downloadReq = new HttpRequestMessage(HttpMethod.Post, build.ManifestDownloadUrl);
            downloadReq.Headers.Add("X-Robust-Download-Protocol", "1");
            downloadReq.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("zstd"));
            downloadReq.Content = new ByteArrayContent(reqBody);
            downloadReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            using var downloadResp = await _httpClient.SendAsync(downloadReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            downloadResp.EnsureSuccessStatusCode();

            Stream stream = await downloadResp.Content.ReadAsStreamAsync(cancellationToken);
            if (downloadResp.Content.Headers.ContentEncoding.Contains("zstd"))
                stream = new ZStdDecompressStream(stream);

            await using (stream)
            {
                await _database.IngestBlobStreamAsync(stream, toDownload, entries, progress, cancellationToken);
            }
        }

        _logger.Information("Linking version manifest in content.db...");
        var versionId = await _database.IngestManifestVersionAsync(
            manifestHashBytes, build.ForkId, build.Version, build.EngineVersion, entries, cancellationToken);

        _logger.Information("Successfully downloaded and ingested manifest content (VersionId: {Id})", versionId);
        return (versionId, null);
    }

    public async Task<(long VersionId, string? LocalZipPath)> EnsureContentDownloadedAsync(
        string downloadUrl,
        string engineVersion,
        string? forkId = null,
        string? forkVersion = null,
        IProgress<float>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync();

        _logger.Information("Downloading content from {Url}", downloadUrl);

        var zipBytes = await DownloadToMemoryAsync(downloadUrl, progress, cancellationToken);
        var zipHash = SHA256.HashData(zipBytes);

        var existingId = await _database.TryGetExistingVersionByZipHashAsync(zipHash, cancellationToken);
        if (existingId.HasValue)
        {
            _logger.Information("Content with matching zip hash already found in DB (VersionId: {Id})", existingId.Value);
            return (existingId.Value, null);
        }

        _logger.Information("Ingesting downloaded client zip into content database...");
        var versionId = await _database.IngestZipArchiveAsync(zipBytes, zipHash, forkId, forkVersion, engineVersion, cancellationToken);
        _logger.Information("Successfully ingested content into content.db (VersionId: {Id})", versionId);

        var localZip = Path.Combine(LauncherPaths.DirContent, $"{Convert.ToHexString(zipHash)}.zip");
        if (!File.Exists(localZip))
            await File.WriteAllBytesAsync(localZip, zipBytes, cancellationToken);

        return (versionId, localZip);
    }

    private async Task<byte[]> DownloadToMemoryAsync(string downloadUrl, IProgress<float>? progress, CancellationToken cancellationToken)
    {
        HttpResponseMessage? response = null;
        try
        {
            Stream stream;
            long totalBytes;

            var isFile = downloadUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
                         (Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) && uri.IsFile) ||
                         File.Exists(downloadUrl);
            if (isFile)
            {
                var filePath = downloadUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
                    ? new Uri(downloadUrl).LocalPath
                    : downloadUrl;
                var fs = File.OpenRead(filePath);
                totalBytes = fs.Length;
                stream = fs;
            }
            else
            {
                response = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                totalBytes = response.Content.Headers.ContentLength ?? -1L;
                stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            }

            await using (stream)
            {
                using var memoryStream = new MemoryStream();
                await stream.CopyToWithProgressAsync(memoryStream, totalBytes, progress, cancellationToken);
                return memoryStream.ToArray();
            }
        }
        finally
        {
            response?.Dispose();
        }
    }
}
