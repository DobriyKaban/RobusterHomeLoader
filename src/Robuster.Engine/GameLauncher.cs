using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Robuster.Core;
using Robuster.Core.Auth;
using Robuster.Core.Hub;
using Robuster.Core.Paths;
using Robuster.Core.Proxy;
using Robuster.Modding;
using Serilog;

namespace Robuster.Engine;

public record RobusterLaunchConfig(
    [property: JsonPropertyName("mods")] List<string> ModDllPaths,
    [property: JsonPropertyName("resource_packs")] List<string> ResourcePackDirectories
);

public class GameLauncher
{
    private readonly ILogger _logger = Log.ForContext<GameLauncher>();
    private readonly ProxySettingsService? _proxySettings;
    private readonly Socks5HttpBridge? _bridge;

    public GameLauncher(ProxySettingsService? proxySettings = null, Socks5HttpBridge? bridge = null)
    {
        _proxySettings = proxySettings;
        _bridge = bridge;
    }

    public Task<Process> LaunchGameAsync(
        string engineZipPath,
        string engineSignature,
        long contentVersion,
        string? overlayZipPath,
        string serverAddress,
        Account? account,
        ServerInfo? serverInfo,
        IEnumerable<IRobusterMod> activeMods,
        IEnumerable<ResourcePack> activeResourcePacks,
        CancellationToken cancellationToken = default,
        HandshakeWatchdog? handshake = null)
    {
        LauncherPaths.EnsureDirectories();

        // Materialised once: the lists are enumerated by the manifest writer and by the launch log,
        // and a lazy iterator would otherwise be walked twice with different results.
        var mods = activeMods as IReadOnlyCollection<IRobusterMod> ?? activeMods.ToList();
        var packs = activeResourcePacks as IReadOnlyCollection<ResourcePack> ?? activeResourcePacks.ToList();

        var launchConfig = LaunchManifest.FromSelection(mods, packs);
        var configPath = LaunchManifest.WriteIfNeeded(launchConfig);

        var loaderPath = FindLoaderExecutable();
        if (string.IsNullOrEmpty(loaderPath) || !File.Exists(loaderPath))
            throw new FileNotFoundException($"Robuster.Loader executable not found at '{loaderPath}'");

        var hasAuthToken = account is { IsGuest: false, Token: not null and not "" };
        var serverAuthMode = serverInfo?.Auth?.Mode;
        if (!hasAuthToken && serverAuthMode == AuthMode.Required)
            throw new InvalidOperationException(
                $"Сервер {serverAddress} требует авторизацию SS14, а активного аккаунта нет. " +
                "Войдите в аккаунт на странице «Аккаунты» и попробуйте подключиться снова.");

        if (!hasAuthToken)
            _logger.Warning(
                "Launching {Address} without an auth token (server auth mode: {AuthMode}). " +
                "Private and whitelisted servers will refuse the connection.",
                serverAddress, serverAuthMode?.ToString() ?? "unknown");

        // Robuster.Loader is a WinExe child: without redirection every [LOADER] trace and engine
        // exception is written into nowhere. The official launcher pipes game output into its own
        // log — we do the same, into logs/game-<timestamp>.log.
        var gameLogPath = Path.Combine(LauncherPaths.DirLogs, $"game-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        // Buffered, and flushed by hand on anything worth reading early. The client writes its log
        // through an OS pipe, so a flush per line here is time the game's own thread spends parked in
        // Console.WriteLine waiting for us to drain — and that thread is also the one pumping the
        // network. One megabyte of buffer costs nothing and removes the coupling. The encoding is
        // spelled out because the only overload carrying a buffer size also demands one, and the
        // default UTF8 would write a byte-order mark into the log.
        var gameLog = new StreamWriter(
            gameLogPath,
            append: false,
            encoding: new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 1024 * 1024)
        {
            AutoFlush = false
        };

        var startInfo = new ProcessStartInfo
        {
            FileName = loaderPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(loaderPath)!
        };

        startInfo.ArgumentList.Add(engineZipPath);
        startInfo.ArgumentList.Add(engineSignature);
        startInfo.ArgumentList.Add(LauncherPaths.PathPublicKey);
        startInfo.ArgumentList.Add("--username");
        startInfo.ArgumentList.Add(account?.Username ?? Constants.FallbackUsername);
        startInfo.ArgumentList.Add("--cvar");
        startInfo.ArgumentList.Add("launch.launcher=true");

        var connectAddr = serverInfo?.ConnectAddress ?? serverAddress;
        if (!string.IsNullOrWhiteSpace(connectAddr))
        {
            // The official launcher hands both addresses with a trailing slash:
            //   --connect-address udp://sf.deadspace14.net:1220/
            //   --ss14-address    ss14s://sf.deadspace14.net/
            // f2's own /info answer has no slash, so we were passing a form the engine has never
            // been fed by the reference launcher. Normalising it here costs nothing and removes one
            // variable from a handshake that goes silent after the transport says "Connected".
            startInfo.ArgumentList.Add("--launcher");
            startInfo.ArgumentList.Add("--connect-address");
            startInfo.ArgumentList.Add(EnsureTrailingSlash(connectAddr));
            startInfo.ArgumentList.Add("--ss14-address");
            startInfo.ArgumentList.Add(EnsureTrailingSlash(serverAddress));
        }

        // Everything the handshake depends on, in one line. When a station accepts the UDP connect
        // and then goes silent, the question is which address, which engine and which key we handed it.
        _logger.Information(
            "Launch target {Ss14Address}: connect address {ConnectAddress} ({ConnectSource}), engine {Engine}, fork {Fork}, build {Build}, mods {Mods}, packs {Packs}",
            serverAddress,
            connectAddr,
            string.IsNullOrWhiteSpace(serverInfo?.ConnectAddress) ? "fell back to the ss14 address itself" : "from the server's /info answer",
            serverInfo?.Build?.EngineVersion ?? "unknown",
            serverInfo?.Build?.ForkId ?? "unknown",
            serverInfo?.Build?.Version ?? "unknown",
            mods.Count,
            packs.Count);

        if (serverInfo?.Build != null)
        {
            AddCVar("build.fork_id", serverInfo.Build.ForkId);
            AddCVar("build.version", serverInfo.Build.Version);
            AddCVar("build.download_url", serverInfo.Build.DownloadUrl);
            AddCVar("build.manifest_url", serverInfo.Build.ManifestUrl);
            AddCVar("build.manifest_download_url", serverInfo.Build.ManifestDownloadUrl);
            AddCVar("build.hash", serverInfo.Build.Hash);
            AddCVar("build.manifest_hash", serverInfo.Build.ManifestHash);
            // The official launcher also sends the engine version it was told to use, and this is the
            // only build cvar we were dropping. The engine reads it back for its own build reporting
            // and for the handshake, so leaving it out makes our argv differ from the reference one.
            AddCVar("build.engine_version", serverInfo.Build.EngineVersion);
        }

        startInfo.EnvironmentVariables["SS14_LOADER_CONTENT_DB"] = LauncherPaths.PathContentDb;
        startInfo.EnvironmentVariables["SS14_LOADER_CONTENT_VERSION"] = contentVersion.ToString();
        startInfo.EnvironmentVariables["SS14_LAUNCHER_PATH"] = Process.GetCurrentProcess().MainModule?.FileName ?? "";
        startInfo.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        startInfo.EnvironmentVariables["DOTNET_TieredPGO"] = "1";
        startInfo.EnvironmentVariables["DOTNET_ReadyToRun"] = "0";
        if (!string.IsNullOrEmpty(configPath))
            startInfo.EnvironmentVariables[LaunchManifest.ConfigEnvironmentVariable] = configPath;
        if (!string.IsNullOrEmpty(overlayZipPath) && File.Exists(overlayZipPath))
            startInfo.EnvironmentVariables["SS14_LOADER_OVERLAY_ZIP"] = overlayZipPath;

        if (hasAuthToken)
        {
            // Robust.Client concatenates this value with "api/..." directly, with no separator of
            // its own. Trimming the trailing slash produces the host "auth.spacestation14.comapi",
            // which no DNS can resolve, and the handshake dies with SocketError 11001
            // ("Этот хост неизвестен") after the game has already connected to the server.
            // The official launcher passes the URL with the slash; we must do the same.
            var authUrl = Constants.AuthUrls[0];

            // Environment variables read by Robust.Client for server authentication.
            // The engine expects the ROBUST_ prefix (matching official SS14.Launcher behavior).
            SetEnv("ROBUST_AUTH_TOKEN", account!.Token);
            SetEnv("ROBUST_AUTH_USERID", account.UserId.ToString());
            SetEnv("ROBUST_AUTH_SERVER", authUrl);
            SetEnv("ROBUST_AUTH_PUBKEY", serverInfo?.Auth?.PublicKey);

            // With a launcher token the client must not run its own login flow. Log it explicitly:
            // "Этот хост неизвестен (auth.spacestation14.com)" in the client means it fell back to
            // that flow, i.e. no token reached it.
            // The pubkey and the auth mode belong in the same line: a 401 in the handshake means the
            // token was rejected, but a rejected *signature* looks identical from the player's side,
            // so both halves of the auth contract have to be visible in one place.
            var pubkey = serverInfo?.Auth?.PublicKey;
            var pubkeyDisplay = string.IsNullOrEmpty(pubkey)
                ? "MISSING"
                : pubkey.Length > 16 ? pubkey[..16] + "…" : pubkey;

            _logger.Information(
                "Passing launcher auth to the game process for {Username}: auth server {AuthUrl}, token {TokenChars} chars (valid until {Expires:u}), server pubkey {Pubkey}, auth mode {Mode}",
                account.Username, authUrl, account.Token.Length, account.TokenExpires,
                pubkeyDisplay, serverInfo?.Auth?.Mode.ToString() ?? "unknown");
        }

        // The client also makes its own HTTPS calls to the auth host. Providers commonly reset that
        // host by SNI (SocketError 10054 in the launcher log), so a correct URL alone is not enough.
        // .NET's HttpClient honours HTTP_PROXY/HTTPS_PROXY, so an HTTP profile is forwarded as-is,
        // and a SOCKS5 profile is served through a loopback CONNECT bridge because .NET has no
        // SOCKS5 environment support at all.
        var proxyForChild = ResolveChildProxy();
        if (proxyForChild != null)
        {
            SetEnv("HTTP_PROXY", proxyForChild.ToString());
            SetEnv("HTTPS_PROXY", proxyForChild.ToString());
            SetEnv("NO_PROXY", "localhost,127.0.0.1,::1");
            _logger.Information("Game process will use proxy {Uri} for its own HTTPS calls", proxyForChild);
        }
        else if (_proxySettings?.IsEnabled == true)
        {
            _logger.Warning(
                "A proxy profile is enabled but no tunnel could be opened for the game process " +
                "(SOCKS5 endpoint {Host}:{Port} unreachable?). The client will connect directly.",
                _proxySettings.Current.Host, _proxySettings.Current.Port);
        }

        _logger.Information("Starting game via loader: {LoaderPath} (game log: {GameLogPath})", loaderPath, gameLogPath);
        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start Robuster.Loader process.");
        }
        catch
        {
            gameLog.Dispose();
            throw;
        }

        process.OutputDataReceived += (_, e) => WriteGameLine(e.Data, error: false);
        process.ErrorDataReceived += (_, e) => WriteGameLine(e.Data, error: true);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.Exited += (_, _) =>
        {
            try { gameLog.Dispose(); } catch { /* the game process is already gone */ }
        };
        process.EnableRaisingEvents = true;

        _logger.Information("Game process spawned with PID {Pid}", process.Id);
        return Task.FromResult(process);

        void WriteGameLine(string? line, bool error)
        {
            if (string.IsNullOrEmpty(line)) return;

            // The handshake is followed line by line so that a station which stops answering is
            // reported by the launcher instead of leaving the client's dialog frozen on
            // "Подключение к серверу…" for the transport's own minute-long timeout. Feeding it here
            // costs one substring check per line and no extra pipe round trip.
            handshake?.Observe(line);

            // 'net:' lines are the handshake itself and belong in the launcher log next to our own
            // "Launch target" line; without them the only record of why a connection died sits in a
            // separate file that nobody is looking at when the lobby hangs.
            var isInteresting = error ||
                line.Contains("net:", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("exception", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("unable", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("denied", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("refus", StringComparison.OrdinalIgnoreCase);

            try
            {
                gameLog.WriteLine(error ? $"[ERR] {line}" : line);
                if (isInteresting)
                    gameLog.Flush();
            }
            catch
            {
                /* the log closed */
            }

            if (isInteresting)
                _logger.Warning("[GAME] {Line}", line);
        }

        void AddCVar(string key, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            startInfo.ArgumentList.Add("--cvar");
            startInfo.ArgumentList.Add($"{key}={value}");
        }

        void SetEnv(string key, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            startInfo.EnvironmentVariables[key] = value;
        }
    }

    /// <summary>
    /// The proxy URL the game process should use, or null when the launcher has no usable tunnel.
    /// HTTP profiles are handed over directly; SOCKS5 profiles go through the loopback bridge.
    /// </summary>
    private Uri? ResolveChildProxy()
    {
        var settings = _proxySettings;
        if (settings == null || !settings.IsEnabled) return null;

        var config = settings.Current;
        if (config.Kind == ProxyKind.Http)
            return config.BuildUri();

        var socks5 = config.AsSocks5();
        if (socks5 == null) return null;

        // Resolved per connection, so changing or disabling the profile in the launcher takes
        // effect for the running game instead of being frozen at spawn time.
        return _bridge?.EnsureStarted(() => settings!.CurrentSocks5);
    }

    /// <summary>Matches the official launcher's argv shape, which always ends both addresses in a slash.</summary>
    private static string EnsureTrailingSlash(string address)
        => address.EndsWith("/", StringComparison.Ordinal) ? address : address + "/";

    public static string FindLoaderExecutable()
    {
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Robuster.Loader.exe" : "Robuster.Loader";

        foreach (var baseDir in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(baseDir)) continue;

            var direct = Path.Combine(baseDir, exeName);
            if (File.Exists(direct)) return direct;

            var curr = new DirectoryInfo(baseDir);
            for (var i = 0; i < 6 && curr != null; i++)
            {
                foreach (var candidate in LoaderCandidates(curr.FullName))
                    if (File.Exists(candidate)) return candidate;
                curr = curr.Parent;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, "loader", exeName);

        IEnumerable<string> LoaderCandidates(string dir)
        {
            yield return Path.Combine(dir, "loader", exeName);
            yield return Path.Combine(dir, "publish", "win-x64", "loader", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Debug", "net10.0", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Release", "net10.0", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Debug", "net10.0", "win-x64", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Release", "net10.0", "win-x64", exeName);
            yield return Path.Combine(dir, "Robuster.Loader", "bin", "Debug", "net10.0", exeName);
            yield return Path.Combine(dir, "Robuster.Loader", "bin", "Release", "net10.0", exeName);
            yield return Path.Combine(dir, "publish", "win-x64", "loader", exeName);
        }
    }
}
