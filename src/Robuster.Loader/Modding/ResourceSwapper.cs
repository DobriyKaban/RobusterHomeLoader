using System.Collections;
using System.Reflection;
using HarmonyLib;
using Robuster.Modding;

namespace Robuster.Loader.Modding;

public static class ResourceSwapper
{
    private static readonly Dictionary<string, string> CanonToDisk = new(StringComparer.OrdinalIgnoreCase);
    private static bool _patched;
    private static Type? _resPathType;
    private static PropertyInfo? _canonPathProp;
    private static readonly IRobusterLogger Logger = RobusterLog.ForContext(typeof(ResourceSwapper).Name);

    public static void Initialize(IEnumerable<string> resourcePackDirs, Assembly clientAssembly, Harmony harmony)
    {
        CanonToDisk.Clear();

        foreach (var dir in resourcePackDirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var (canonical, disk) in ResourcePackManager.EnumerateCanonicalFiles(dir))
                CanonToDisk[canonical] = disk;
        }

        if (CanonToDisk.Count == 0)
        {
            Logger.Information("No resource pack overrides found.");
            return;
        }

        Logger.Information("ResourceSwapper loaded {Count} file overrides from active packs.", CanonToDisk.Count);
        ApplyPatches(clientAssembly, harmony);
    }

    private static void ApplyPatches(Assembly clientAssembly, Harmony harmony)
    {
        if (_patched) return;

        try
        {
            var sharedAsm = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "Robust.Shared") ?? clientAssembly;

            _resPathType = sharedAsm.GetType("Robust.Shared.Utility.ResPath") ?? clientAssembly.GetType("Robust.Shared.Utility.ResPath");
            if (_resPathType != null)
            {
                _canonPathProp = _resPathType.GetProperty("CanonPath", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            }

            var resourceManagerType = sharedAsm.GetType("Robust.Shared.Content.IResourceManager")
                ?? sharedAsm.GetType("Robust.Shared.Content.ResourceManager")
                ?? clientAssembly.GetType("Robust.Client.ResourceManagement.IResourceCache");

            if (resourceManagerType == null || _resPathType == null)
            {
                Logger.Warning("Could not find IResourceManager or ResPath type in assemblies. Skipping resource swapper patch.");
                return;
            }

            var tryReadMethod = AccessTools.Method(resourceManagerType, "TryContentFileRead", new[] { _resPathType, typeof(Stream).MakeByRefType() });
            if (tryReadMethod != null)
            {
                var prefix = new HarmonyMethod(typeof(ResourceSwapper), nameof(TrySwapContentReadPrefix));
                harmony.Patch(tryReadMethod, prefix: prefix);
                Logger.Information("Successfully patched IResourceManager.TryContentFileRead");
            }

            var findFilesMethod = AccessTools.Method(resourceManagerType, "ContentFindFiles", new[] { _resPathType });            if (findFilesMethod != null)
            {
                var postfix = new HarmonyMethod(typeof(ResourceSwapper), nameof(SwapContentFindFilesPostfix));
                harmony.Patch(findFilesMethod, postfix: postfix);
                Logger.Information("Successfully patched IResourceManager.ContentFindFiles");
            }

            _patched = true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to apply ResourceSwapper Harmony patches");
        }
    }

    private static bool TrySwapContentReadPrefix(object? path, ref Stream? fileStream, ref bool __result)
    {
        var canon = NormalizeCanonPath(path);

        if (CanonToDisk.TryGetValue(canon, out var diskPath))
        {
            try
            {
                fileStream = new FileStream(diskPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                __result = true;
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to read resource pack override at {DiskPath}", diskPath);
            }
        }

        return true;
    }

    private static void SwapContentFindFilesPostfix(object? path, ref dynamic __result)
    {
        if (_resPathType == null || __result == null)
            return;

        if (__result is not IEnumerable existingItems)
            return;

        var constructor = AccessTools.Constructor(_resPathType, [typeof(string)]);
        if (constructor == null) return;

        var requestedPath = NormalizeCanonPath(path);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var listType = typeof(List<>).MakeGenericType(_resPathType);
        var mergedList = (IList)Activator.CreateInstance(listType)!;

        foreach (var item in existingItems)
        {
            var cp = NormalizeCanonPath(item);
            if (seen.Add(cp))
            {
                mergedList.Add(item);
            }
        }

        foreach (var (over, _) in CanonToDisk)
        {
            if (IsPathInside(over, requestedPath) && seen.Add(over))
            {
                mergedList.Add(constructor.Invoke([over]));
            }
        }

        __result = mergedList;
    }

    private static string NormalizeCanonPath(object? pathObj)
    {
        if (pathObj == null) return "/";

        string? pathStr;
        if (pathObj is string s)
            pathStr = s;
        else
            pathStr = _canonPathProp?.GetValue(pathObj) as string ?? pathObj.ToString();

        if (string.IsNullOrEmpty(pathStr)) return "/";

        var norm = pathStr.Replace('\\', '/').ToLowerInvariant();
        if (!norm.StartsWith('/')) norm = "/" + norm;
        return norm;
    }

    private static bool IsPathInside(string file, string folder)
    {
        if (folder == "/") return true;
        var folderPrefix = folder.EndsWith('/') ? folder : folder + "/";
        return file.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
    }
}
