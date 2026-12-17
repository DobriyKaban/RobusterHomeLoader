using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Sockets;
using Serilog;

namespace Robuster.Core.Hub;

public class HubApiClient(HttpClient? httpClient = null)
{
    private readonly HttpClient _httpClient = httpClient ?? LauncherHttp.CreateClient(Constants.RequestTimeout);
    private readonly ILogger _logger = Log.ForContext<HubApiClient>();

    /// <summary>
    /// Per-attempt budget. The shared HttpClient has a much larger total timeout, so without this
    /// a single black-holed endpoint (blocked host, dead proxy) stalls the whole flow for minutes
    /// and the UI sits on "Получаем сведения о сервере…" forever.
    /// </summary>
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(12);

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

                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(AttemptTimeout);

                var entries = await _httpClient.GetFromJsonAsync<List<HubServerEntry>>(url, LauncherHttp.JsonOptions, attempt.Token);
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
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastException = new TimeoutException($"Хаб {hub} не ответил за {AttemptTimeout.TotalSeconds:0} с.");
                _logger.Warning("Hub {HubUrl} did not answer within {Timeout}s, trying next fallback...", hub, AttemptTimeout.TotalSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastException = ex;
                _logger.Warning(ex, "Failed to fetch servers from hub {HubUrl}, trying next fallback...", hub);
            }
        }

        if (lastException != null)
            throw new InvalidOperationException(DescribeFailure(lastException), lastException);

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

        // The server itself is usually reachable even when the hub is reset by a provider, and the
        // direct answer already carries the build info we need. Ask it first, then fall back to the
        // hub. This ordering is what makes "connect without a tunnel" work at all.
        var candidates = new List<(string Url, bool RequiresBuild)>();

        var httpUri = ParseSs14ToHttp(serverAddress);
        if (httpUri != null)
            candidates.Add((new Uri(httpUri, "info").ToString(), false));

        foreach (var hub in Constants.DefaultHubUrls)
            candidates.Add(($"{hub.TrimEnd('/')}/api/servers/info?url={Uri.EscapeDataString(serverAddress)}", true));

        Exception? lastException = null;

        foreach (var (url, requiresBuild) in candidates)
        {
            try
            {
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attempt.CancelAfter(AttemptTimeout);

                using var response = await _httpClient.GetAsync(url, attempt.Token);
                if (!response.IsSuccessStatusCode) continue;

                var info = await response.Content.ReadFromJsonAsync<ServerInfo>(LauncherHttp.JsonOptions, attempt.Token);
                if (info == null || (requiresBuild && info.Build == null)) continue;

                sw.Stop();
                FixupBuildDownloadUrl(info, serverAddress);
                return (info, (int)sw.ElapsedMilliseconds);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastException = new TimeoutException($"{url} не ответил за {AttemptTimeout.TotalSeconds:0} с.");
                _logger.Warning("Server info request to {Url} timed out", url);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastException = ex;
                _logger.Debug(ex, "Query failed for {ServerAddress} via {Url}", serverAddress, url);
            }
        }

        sw.Stop();
        if (lastException != null)
            _logger.Warning("All server info endpoints failed for {ServerAddress}: {Reason}", serverAddress, lastException.Message);

        return (null, -1);
    }

    /// <summary>Turns a transport exception into something a player can act on.</summary>
    public static string DescribeFailure(Exception ex)
    {
        var inner = ex is AggregateException agg ? agg.Flatten().InnerExceptions.FirstOrDefault() ?? ex : ex;

        return inner switch
        {
            TaskCanceledException or TimeoutException =>
                "Нет ответа от хаба (таймаут). Если прокси или VPN не отвечает, отключи прокси в Инструменты → Прокси.",
            HttpRequestException httpEx when httpEx.InnerException is SocketException sock =>
                sock.SocketErrorCode switch
                {
                    System.Net.Sockets.SocketError.HostNotFound =>
                        "DNS не разрешает имя хаба. Проверь сеть или включи прокси в Инструменты → Прокси.",
                    System.Net.Sockets.SocketError.ConnectionRefused =>
                        "Хаб отклонил соединение. Проверь прокси/VPN или адрес сервера.",
                    System.Net.Sockets.SocketError.NetworkUnreachable or
                    System.Net.Sockets.SocketError.NetworkDown =>
                        "Сеть недоступна. Проверь подключение.",
                    _ => $"Соединение не установлено: {sock.SocketErrorCode}."
                },
            HttpRequestException httpEx => $"HTTP-ошибка: {httpEx.Message}",
            _ => inner.Message
        };
    }

    private static void FixupBuildDownloadUrl(ServerInfo info, string serverAddress)
    {
        var build = info.Build;
        if (build == null || (!string.IsNullOrEmpty(build.DownloadUrl) && !build.Acz)) return;

        var httpUri = ParseSs14ToHttp(serverAddress);
        if (httpUri == null) return;

        if (string.IsNullOrEmpty(build.DownloadUrl))
            build = build with { DownloadUrl = new Uri(httpUri, "client.zip").ToString() };

        if (build.Acz)
            build = build with
            {
                ManifestUrl = build.ManifestUrl ?? new Uri(httpUri, "manifest.txt").ToString(),
                ManifestDownloadUrl = build.ManifestDownloadUrl ?? new Uri(httpUri, "download").ToString()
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
