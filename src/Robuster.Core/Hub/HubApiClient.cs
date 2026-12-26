using System.Diagnostics;
using System.Net.Http.Json;
using Serilog;

namespace Robuster.Core.Hub;

public class HubApiClient(HttpClient? httpClient = null)
{
    private readonly HttpClient _httpClient = httpClient ?? LauncherHttp.CreateClient(Constants.RequestTimeout);
    private readonly ILogger _logger = Log.ForContext<HubApiClient>();

    public async Task<List<ServerDisplayItem>> GetHubServersAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<ServerDisplayItem>();
        Exception? lastException = null;

        foreach (var hub in Constants.DefaultHubUrls)
        {
            try
            {
                var url = $"{hub.TrimEnd('/')}/api/servers";
                _logger.Information("Fetching server list from hub {Url}", url);

                var entries = await _httpClient.GetFromJsonAsync<List<HubServerEntry>>(url, LauncherHttp.JsonOptions, cancellationToken);
                if (entries == null) continue;

                result = entries
                    .Where(entry => entry.StatusData != null)
                    .Select(entry => new ServerDisplayItem
                    {
                        Address = entry.Address,
                        Name = string.IsNullOrWhiteSpace(entry.StatusData!.Name) ? entry.Address : entry.StatusData.Name.Trim(),
                        Players = entry.StatusData.Players,
                        MaxPlayers = entry.StatusData.SoftMaxPlayers,
                        Map = entry.StatusData.Map,
                        GameMode = entry.StatusData.Preset,
                        RoundStartTime = entry.StatusData.RoundStartTime,
                        Tags = NormalizeTags(entry)
                    })
                    .ToList();

                _logger.Information("Retrieved {Count} servers from hub {HubUrl}", result.Count, hub);
                return result;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastException = ex;
                _logger.Warning(ex, "Failed to fetch servers from hub {HubUrl}, trying next fallback...", hub);
            }
        }

        if (lastException != null)
            throw new InvalidOperationException("Не удалось связаться ни с одним из серверов хаба.", lastException);

        return result;
    }

    private static string[] NormalizeTags(HubServerEntry entry) =>
        (entry.StatusData?.Tags ?? [])
        .Concat(entry.InferredTags ?? [])
        .Where(tag => !string.IsNullOrWhiteSpace(tag))
        .Select(tag => tag.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public async Task<(ServerInfo? Info, int PingMs)> QueryServerInfoAsync(string serverAddress, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var candidates = new List<(string Url, bool RequiresBuild)>();

        var httpUri = ParseSs14ToHttp(serverAddress);
        if (httpUri != null)
            candidates.Add((new Uri(httpUri, "info").ToString(), false));

        candidates.AddRange(Constants.DefaultHubUrls
            .Select(hub => (Url: $"{hub.TrimEnd('/')}/api/servers/info?url={Uri.EscapeDataString(serverAddress)}", RequiresBuild: true)));

        foreach (var (url, requiresBuild) in candidates)
        {
            try
            {
                using var response = await _httpClient.GetAsync(url, cancellationToken);
                if (!response.IsSuccessStatusCode) continue;

                var info = await response.Content.ReadFromJsonAsync<ServerInfo>(LauncherHttp.JsonOptions, cancellationToken);
                if (info == null || (requiresBuild && info.Build == null)) continue;

                sw.Stop();
                FixupBuildDownloadUrl(info, serverAddress);
                return (info, (int)sw.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Debug(ex, "Query failed for {ServerAddress} via {Url}", serverAddress, url);
            }
        }

        sw.Stop();
        return (null, -1);
    }

    public static void FixupBuildDownloadUrl(ServerInfo info, string serverAddress)
    {
        var build = info.Build;
        if (build == null || (!string.IsNullOrWhiteSpace(build.DownloadUrl) && !build.Acz)) return;

        var httpUri = ParseSs14ToHttp(serverAddress);
        if (httpUri == null) return;

        if (string.IsNullOrWhiteSpace(build.DownloadUrl))
            build = build with { DownloadUrl = new Uri(httpUri, "client.zip").ToString() };

        if (build.Acz)
            build = build with
            {
                ManifestUrl = string.IsNullOrWhiteSpace(build.ManifestUrl)
                    ? new Uri(httpUri, "manifest.txt").ToString()
                    : build.ManifestUrl,
                ManifestDownloadUrl = string.IsNullOrWhiteSpace(build.ManifestDownloadUrl)
                    ? new Uri(httpUri, "download").ToString()
                    : build.ManifestDownloadUrl
            };

        info.Build = build;
    }

    public static Uri? ParseSs14ToHttp(string address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;

        var clean = address.Trim();
        var isSecure = clean.StartsWith("ss14s://", StringComparison.OrdinalIgnoreCase);
        var isPlain = clean.StartsWith("ss14://", StringComparison.OrdinalIgnoreCase);

        if (!isSecure && !isPlain)
        {
            if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return Uri.TryCreate(clean, UriKind.Absolute, out var direct) ? direct : null;

            clean = "ss14://" + clean;
            isPlain = true;
        }

        var hostPart = clean[(clean.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var builder = new UriBuilder((isSecure ? "https://" : "http://") + hostPart);

        if (isPlain && (builder.Port == -1 || builder.Port == 80) && !hostPart.Contains(':'))
            builder.Port = 1212;

        if (!builder.Path.EndsWith('/'))
            builder.Path += "/";

        return builder.Uri;
    }
}
