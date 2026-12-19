using System.Runtime.InteropServices;

namespace Robuster.Core.Paths;

public static class LauncherPaths
{
    public static readonly string AppFolderName = "RobusterHomeLoader";

    public static readonly string DirUserData = GetUserDataDir();
    public static readonly string DirLocalData = GetLocalUserDataDir();
    public static readonly string DirPortableData = GetPortableDataDir();

    public static readonly string DirEngines = Path.Combine(DirLocalData, "engines");
    public static readonly string DirModules = Path.Combine(DirLocalData, "modules");
    public static readonly string DirContent = Path.Combine(DirLocalData, "content");
    public static readonly string DirMods = Path.Combine(DirPortableData, "mods");
    public static readonly string DirResourcePacks = Path.Combine(DirPortableData, "resourcepacks");
    public static readonly string DirAddons = Path.Combine(DirPortableData, "addons");
    public static readonly string DirAddonData = Path.Combine(DirUserData, "addon-data");
    public static readonly string DirThemes = Path.Combine(DirUserData, "themes");
    public static readonly string DirLogs = Path.Combine(DirUserData, "logs");

    public static readonly string PathLauncherDb = Path.Combine(DirUserData, "launcher.db");
    public static readonly string PathContentDb = Path.Combine(DirLocalData, "content.db");
    public static readonly string PathPublicKey = Path.Combine(DirLocalData, "signing_key");

    public const string OfficialPublicKey =
        "-----BEGIN PUBLIC KEY-----\n" +
        "MCowBQYDK2VwAyEApQ9mAhMLbmhQqRH7itgNo75S5rCSMsMXvVRmMv1d9NQ=\n" +
        "-----END PUBLIC KEY-----\n";

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DirUserData);
        Directory.CreateDirectory(DirLocalData);
        Directory.CreateDirectory(DirEngines);
        Directory.CreateDirectory(DirModules);
        Directory.CreateDirectory(DirContent);
        Directory.CreateDirectory(DirMods);
        Directory.CreateDirectory(DirResourcePacks);
        Directory.CreateDirectory(DirAddons);
        Directory.CreateDirectory(DirLogs);

        if (!File.Exists(PathPublicKey))
        {
            File.WriteAllText(PathPublicKey, OfficialPublicKey);
        }
    }

    private static string GetUserDataDir()
    {
        var overrideRoot = Environment.GetEnvironmentVariable("ROBUSTER_DATA_DIR");
        if (!string.IsNullOrEmpty(overrideRoot))
            return overrideRoot;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            var baseDir = string.IsNullOrEmpty(xdgDataHome)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
                : xdgDataHome;
            return Path.Combine(baseDir, AppFolderName);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", AppFolderName);
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);
    }

    private static string GetLocalUserDataDir()
    {
        var overrideRoot = Environment.GetEnvironmentVariable("ROBUSTER_DATA_DIR");
        if (!string.IsNullOrEmpty(overrideRoot))
            return overrideRoot;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);
        }

        return GetUserDataDir();
    }

    private static string GetPortableDataDir()
    {
        var overrideRoot = Environment.GetEnvironmentVariable("ROBUSTER_DATA_DIR");
        if (!string.IsNullOrEmpty(overrideRoot))
            return overrideRoot;

        var candidates = new List<string>();
        var processDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(processDir))
            candidates.Add(processDir);
        if (!string.IsNullOrEmpty(AppContext.BaseDirectory))
        {
            candidates.Add(AppContext.BaseDirectory);
            var parent = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (parent != null)
                candidates.Add(parent.FullName);
        }

        foreach (var root in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dataDir = Path.Combine(root, "data");
            var binDir = Path.Combine(root, "bin");
            if (Directory.Exists(binDir) && Directory.Exists(dataDir))
                return dataDir;
        }

        return DirUserData;
    }
}
