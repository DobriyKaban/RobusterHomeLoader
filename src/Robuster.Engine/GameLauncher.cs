using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Robuster.Core;
using Robuster.Core.Auth;
using Robuster.Core.Hub;
using Robuster.Core.Paths;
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
        CancellationToken cancellationToken = default)
    {
        LauncherPaths.EnsureDirectories();

        string? configPath = null;
        var enabledMods = activeMods.Where(m => m.IsEnabled).Select(m => m.Id).ToList();
        var enabledPacks = activeResourcePacks.Where(p => p.IsEnabled).OrderBy(p => p.Priority).Select(p => p.DirectoryPath).ToList();

        if (enabledMods.Count > 0 || enabledPacks.Count > 0)
        {
            configPath = Path.Combine(LauncherPaths.DirUserData, "robuster_launch.json");
            File.WriteAllText(configPath, JsonSerializer.Serialize(
                new RobusterLaunchConfig(enabledMods, enabledPacks), new JsonSerializerOptions { WriteIndented = true }));
        }

        var loaderPath = FindLoaderExecutable();
        if (string.IsNullOrEmpty(loaderPath) || !File.Exists(loaderPath))
            throw new FileNotFoundException($"Robuster.Loader executable not found at '{loaderPath}'");

        var startInfo = new ProcessStartInfo
        {
            FileName = loaderPath,
            UseShellExecute = false,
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
        if (!string.IsNullOrEmpty(configPath))
            startInfo.EnvironmentVariables["ROBUSTER_CONFIG_PATH"] = configPath;
        if (!string.IsNullOrEmpty(overlayZipPath) && File.Exists(overlayZipPath))
            startInfo.EnvironmentVariables["SS14_LOADER_OVERLAY_ZIP"] = overlayZipPath;

        if (account is { IsGuest: false, Token: not null and not "" })
        {
            foreach (var (key, value) in new (string Key, string? Value)[]
            {
                ("ROBUST_AUTH_TOKEN", account.Token),
                ("ROBUST_AUTH_USERID", account.UserId.ToString()),
                ("ROBUST_AUTH_SERVER", Constants.AuthUrls[0]),
                ("ROBUST_AUTH_PUBKEY", serverInfo?.Auth?.PublicKey)
            })
            {
                if (string.IsNullOrEmpty(value)) continue;
                startInfo.EnvironmentVariables[key] = value;
                AddCVar(key, value);
            }
        }

        _logger.Information("Starting game via loader: {LoaderPath}", loaderPath);
        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start Robuster.Loader process.");

        _logger.Information("Game process spawned with PID {Pid}", process.Id);
        return Task.FromResult(process);

        void AddCVar(string key, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            startInfo.ArgumentList.Add("--cvar");
            startInfo.ArgumentList.Add($"{key}={value}");
        }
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
            yield return Path.Combine(dir, "publish", "win-x64", "loader", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Debug", "net10.0", exeName);
            yield return Path.Combine(dir, "src", "Robuster.Loader", "bin", "Release", "net10.0", exeName);
            yield return Path.Combine(dir, "Robuster.Loader", "bin", "Debug", "net10.0", exeName);
            yield return Path.Combine(dir, "Robuster.Loader", "bin", "Release", "net10.0", exeName);
        }
    }
}
