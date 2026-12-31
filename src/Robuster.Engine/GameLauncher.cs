using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using Robuster.Core;
using Robuster.Core.Auth;
using Robuster.Core.Hub;
using Robuster.Core.Paths;
using Robuster.Modding;
using Serilog;

namespace Robuster.Engine;

public record RobusterLaunchLoggingConfig(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("debug")] bool Debug,
    [property: JsonPropertyName("trace")] bool Trace,
    [property: JsonPropertyName("separate")] bool Separate
);

public record RobusterLaunchHwidConfig(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("modern")] string ModernHwid,
    [property: JsonPropertyName("legacy")] string LegacyHwid,
    [property: JsonPropertyName("admin_guid")] string AdminGuid
);

public record RobusterLaunchConfig(
    [property: JsonPropertyName("mods")] List<string> ModDllPaths,
    [property: JsonPropertyName("resource_packs")] List<string> ResourcePackDirectories,
    [property: JsonPropertyName("logging"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    RobusterLaunchLoggingConfig? Logging = null,
    [property: JsonPropertyName("hwid"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    RobusterLaunchHwidConfig? Hwid = null
);

public class GameLauncher
{
    private readonly ILogger _logger = Log.ForContext<GameLauncher>();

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
        IReadOnlyDictionary<string, string?>? extraEnvironment = null,
        CancellationToken cancellationToken = default,
        GameLoggingOptions? loggingOptions = null,
        Action<bool, bool, string>? onGameLogLine = null,
        HwidSpooferOptions? hwidOptions = null,
        RobusterLaunchHwidConfig? hwidConfig = null)
    {
        LauncherPaths.EnsureDirectories();

        var launchConfig = LaunchManifest.FromSelection(activeMods, activeResourcePacks, loggingOptions, hwidConfig);
        var configPath = LaunchManifest.WriteIfNeeded(launchConfig);

        var loaderPath = FindLoaderExecutable();
        if (string.IsNullOrEmpty(loaderPath) || !File.Exists(loaderPath))
            throw new FileNotFoundException($"Robuster.Loader executable not found at '{loaderPath}'");

        var redirectClientOutput = loggingOptions?.LogClient == true;
        var startInfo = new ProcessStartInfo
        {
            FileName = loaderPath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(loaderPath)!,
            RedirectStandardOutput = redirectClientOutput,
            RedirectStandardError = redirectClientOutput,
            StandardOutputEncoding = redirectClientOutput ? Encoding.UTF8 : null,
            StandardErrorEncoding = redirectClientOutput ? Encoding.UTF8 : null
        };

        startInfo.ArgumentList.Add(engineZipPath);
        startInfo.ArgumentList.Add(engineSignature);
        startInfo.ArgumentList.Add(LauncherPaths.PathPublicKey);
        startInfo.ArgumentList.Add("--username");
        startInfo.ArgumentList.Add(account?.Username ?? Constants.FallbackUsername);
        startInfo.ArgumentList.Add("--cvar");
        startInfo.ArgumentList.Add("launch.launcher=true");

        var connectAddr = ResolveConnectAddress(serverInfo?.ConnectAddress, serverAddress);
        if (!string.IsNullOrWhiteSpace(connectAddr))
        {
            startInfo.ArgumentList.Add("--launcher");
            startInfo.ArgumentList.Add("--connect-address");
            startInfo.ArgumentList.Add(connectAddr);
            startInfo.ArgumentList.Add("--ss14-address");
            startInfo.ArgumentList.Add(serverAddress);
        }

        if (serverInfo?.Build != null)
        {
            AddCVar("build.fork_id", serverInfo.Build.ForkId);
            AddCVar("build.version", serverInfo.Build.Version);
            AddCVar("build.download_url", serverInfo.Build.DownloadUrl);
            AddCVar("build.manifest_url", serverInfo.Build.ManifestUrl);
            AddCVar("build.manifest_download_url", serverInfo.Build.ManifestDownloadUrl);
            AddCVar("build.hash", serverInfo.Build.Hash);
            AddCVar("build.manifest_hash", serverInfo.Build.ManifestHash);
        }

        startInfo.EnvironmentVariables["SS14_LOADER_CONTENT_DB"] = LauncherPaths.PathContentDb;
        startInfo.EnvironmentVariables["SS14_LOADER_CONTENT_VERSION"] = contentVersion.ToString();
        startInfo.EnvironmentVariables["SS14_LAUNCHER_PATH"] = Process.GetCurrentProcess().MainModule?.FileName ?? "";
        startInfo.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        startInfo.EnvironmentVariables["DOTNET_TieredPGO"] = "0";
        startInfo.EnvironmentVariables["DOTNET_ReadyToRun"] = "0";
        if (!string.IsNullOrEmpty(configPath))
            startInfo.EnvironmentVariables[LaunchManifest.ConfigEnvironmentVariable] = configPath;
        if (!string.IsNullOrEmpty(overlayZipPath) && File.Exists(overlayZipPath))
            startInfo.EnvironmentVariables["SS14_LOADER_OVERLAY_ZIP"] = overlayZipPath;

        if (hwidOptions?.DisallowAuthHwid == true)
            startInfo.EnvironmentVariables["ROBUST_AUTH_ALLOW_HWID"] = "0";

        if (serverInfo?.Auth?.Mode != AuthMode.Disabled && account is { IsGuest: false, Token: not null and not "" })
        {
            var authUrl = ResolveAuthServerUrl();

            SetEnv("ROBUST_AUTH_TOKEN", account.Token);
            SetEnv("ROBUST_AUTH_USERID", account.UserId.ToString());
            SetEnv("ROBUST_AUTH_SERVER", authUrl);
            SetEnv("ROBUST_AUTH_PUBKEY", serverInfo?.Auth?.PublicKey);
        }

        if (extraEnvironment != null)
        {
            foreach (var (key, value) in extraEnvironment)
            {
                if (string.IsNullOrEmpty(key)) continue;
                startInfo.EnvironmentVariables[key] = value ?? "";
            }
        }

        _logger.Information("Starting game via loader: {LoaderPath}", loaderPath);
        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start Robuster.Loader process.");

        if (redirectClientOutput && loggingOptions != null)
            AttachClientLogging(process, loggingOptions, onGameLogLine);

        _logger.Information("Game process spawned with PID {Pid}", process.Id);
        return Task.FromResult(process);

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

    public static string ResolveAuthServerUrl()
    {
        return Constants.AuthUrls[0].TrimEnd('/') + "/";
    }

    public static string ResolveConnectAddress(string? explicitConnectAddress, string serverAddress)
    {
        if (!string.IsNullOrWhiteSpace(explicitConnectAddress))
            return explicitConnectAddress.Trim();

        if (string.IsNullOrWhiteSpace(serverAddress))
            return string.Empty;

        if (!serverAddress.Contains("://", StringComparison.Ordinal))
            serverAddress = "ss14://" + serverAddress;

        if (!Uri.TryCreate(serverAddress, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
            return serverAddress;

        var port = uri.Port > 0 ? uri.Port : 1212;
        return new UriBuilder
        {
            Scheme = "udp",
            Host = uri.Host,
            Port = port
        }.Uri.ToString();
    }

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
            yield return Path.Combine(dir, "bin", "loader", exeName);
            yield return Path.Combine(dir, "publish", "win-x64", "bin", "loader", exeName);
            yield return Path.Combine(dir, "publish", "win-x64", "loader", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Debug", "net10.0-windows", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Release", "net10.0-windows", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Debug", "net10.0-windows", "win-x64", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Release", "net10.0-windows", "win-x64", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Debug", "net10.0", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Release", "net10.0", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Debug", "net10.0", "win-x64", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Release", "net10.0", "win-x64", exeName);
            yield return Path.Combine(dir, "Robuster.Loader", "bin", "Debug", "net10.0", exeName);
            yield return Path.Combine(dir, "Robuster.Loader", "bin", "Release", "net10.0", exeName);
            yield return Path.Combine(dir, "publish", "win-x64", "loader", exeName);
        }
    }

    private void AttachClientLogging(Process process, GameLoggingOptions options, Action<bool, bool, string>? onGameLogLine)
    {
        LauncherPaths.EnsureDirectories();
        var stdoutPath = Path.Combine(LauncherPaths.DirLogs, "client-stdout.log");
        var stderrPath = Path.Combine(LauncherPaths.DirLogs, "client-stderr.log");
        var loaderPath = Path.Combine(LauncherPaths.DirLogs, "client-loader.log");

        if (!options.SeparateModLogger && File.Exists(loaderPath))
        {
            try { File.Delete(loaderPath); } catch { }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await using var stdoutStream = new FileStream(stdoutPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
                await using var stderrStream = new FileStream(stderrPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
                await using var loaderStream = options.SeparateModLogger
                    ? new FileStream(loaderPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true)
                    : null;

                await using var stdoutWriter = new StreamWriter(stdoutStream, new UTF8Encoding(false)) { AutoFlush = true };
                await using var stderrWriter = new StreamWriter(stderrStream, new UTF8Encoding(false)) { AutoFlush = true };
                await using var loaderWriter = loaderStream != null ? new StreamWriter(loaderStream, new UTF8Encoding(false)) { AutoFlush = true } : null;
                var loaderLock = new object();

                async Task PumpAsync(StreamReader reader, StreamWriter defaultWriter, bool isError)
                {
                    while (true)
                    {
                        var line = await reader.ReadLineAsync();
                        if (line == null) break;

                        var isLoader = IsLoaderOrModLine(line);
                        if (options.SeparateModLogger && isLoader && loaderWriter != null)
                        {
                            lock (loaderLock)
                                loaderWriter.WriteLine(line);
                        }
                        else
                        {
                            await defaultWriter.WriteLineAsync(line);
                        }

                        try
                        {
                            onGameLogLine?.Invoke(isError, isLoader, line);
                        }
                        catch
                        {
                        }
                    }
                }

                await Task.WhenAll(
                    PumpAsync(process.StandardOutput, stdoutWriter, isError: false),
                    PumpAsync(process.StandardError, stderrWriter, isError: true));
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Client pipe logging stopped for PID {Pid}", process.Id);
            }
        });
    }

    private static bool IsLoaderOrModLine(string line) =>
        line.StartsWith("[ROBUSTER]", StringComparison.Ordinal) ||
        line.StartsWith("[LOADER]", StringComparison.Ordinal) ||
        line.StartsWith("[RobusterHomeDLC]", StringComparison.Ordinal) ||
        line.StartsWith("[STEALTH", StringComparison.Ordinal) ||
        line.StartsWith("[Sedition]", StringComparison.Ordinal) ||
        line.StartsWith("[HOTRELOAD]", StringComparison.Ordinal) ||
        line.StartsWith("[INFO] [", StringComparison.Ordinal) ||
        line.StartsWith("[WARN] [", StringComparison.Ordinal) ||
        line.StartsWith("[ERROR] [", StringComparison.Ordinal) ||
        line.StartsWith("[DEBUG] [", StringComparison.Ordinal);
}
