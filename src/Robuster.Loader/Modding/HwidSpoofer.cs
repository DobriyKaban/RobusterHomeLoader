using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using HarmonyLib;
using Robuster.Modding;

namespace Robuster.Loader.Modding;

public static class HwidSpoofer
{
    private static readonly IRobusterLogger Logger = RobusterLog.ForContext(nameof(HwidSpoofer));
    private static byte[] _modernBytes = [];
    private static byte[] _legacyBytes = [];
    private static string _adminGuid = string.Empty;
    private static bool _enabled;
    private static int _enginePatched;
    private static int _contentPatched;

    public static bool IsEnabled => _enabled;

    public static void ConfigureFromJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("hwid", out var hwid))
            {
                _enabled = false;
                return;
            }

            _enabled = hwid.TryGetProperty("enabled", out var en) && en.GetBoolean();
            if (!_enabled)
                return;

            var modern = hwid.TryGetProperty("modern", out var mod) ? mod.GetString() : null;
            var legacy = hwid.TryGetProperty("legacy", out var leg) ? leg.GetString() : null;
            var adminGuid = hwid.TryGetProperty("admin_guid", out var guid) ? guid.GetString() : null;

            _modernBytes = ConvertToBytes(modern);
            _legacyBytes = ConvertToBytes(legacy);
            _adminGuid = adminGuid?.Trim() ?? string.Empty;

            Logger.Information("HWID Spoofer configured (modernSet={HasModern}, legacySet={HasLegacy}, guidSet={HasGuid}).",
                _modernBytes.Length > 0, _legacyBytes.Length > 0, !string.IsNullOrEmpty(_adminGuid));
        }
        catch (Exception ex)
        {
            _enabled = false;
            Logger.Warning(ex, "Failed to parse HWID Spoofer config from launch manifest.");
        }
    }

    public static void PatchEngineTypes(Harmony harmony)
    {
        if (!_enabled)
            return;

        if (Interlocked.Exchange(ref _enginePatched, 1) != 0)
            return;

        var basicHwid = FindType("Robust.Client.HWId.BasicHWId");
        var dummyHwid = FindType("Robust.Shared.Network.DummyHWId");

        if (basicHwid == null && dummyHwid == null)
        {
            Interlocked.Exchange(ref _enginePatched, 0);
            Logger.Warning("No HWId types found during engine patch pass.");
            return;
        }

        if (basicHwid != null)
            PatchHwidType(harmony, basicHwid);

        if (dummyHwid != null)
            PatchHwidType(harmony, dummyHwid);
    }

    public static void PatchContentTypes(Harmony harmony)
    {
        if (!_enabled)
            return;

        if (Interlocked.Exchange(ref _enginePatched, 1) == 0)
        {
            var basicHwid = FindType("Robust.Client.HWId.BasicHWId");
            var dummyHwid = FindType("Robust.Shared.Network.DummyHWId");
            if (basicHwid != null) PatchHwidType(harmony, basicHwid);
            if (dummyHwid != null) PatchHwidType(harmony, dummyHwid);
        }

        if (Interlocked.Exchange(ref _contentPatched, 1) != 0)
            return;

        var adminInfo = FindType("Content.Client.Administration.Systems.AdminInfoSystem");
        if (adminInfo == null)
        {
            Logger.Warning("AdminInfoSystem type not found; skipping admin GUID spoof.");
            return;
        }

        var method = AccessTools.Method(adminInfo, "i");
        var prefix = typeof(HwidSpoofer).GetMethod(nameof(PrefixAdminInfo), BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null || prefix == null)
            return;

        try
        {
            harmony.Patch(method, prefix: new HarmonyMethod(prefix));
            Logger.Information("Patched {Type}.i for admin GUID spoofing.", adminInfo.FullName);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to patch {Type}.i", adminInfo.FullName);
        }
    }

    private static void PatchHwidType(Harmony harmony, Type targetType)
    {
        if (OperatingSystem.IsWindows())
            PatchMethod(harmony, targetType, "GetLegacy", nameof(PostfixLegacy), isPrefix: false);

        PatchMethod(harmony, targetType, "GetModern", nameof(PostfixModern), isPrefix: false);
    }

    private static void PatchMethod(Harmony harmony, Type targetType, string methodName, string hookName, bool isPrefix)
    {
        var method = AccessTools.Method(targetType, methodName);
        var hook = typeof(HwidSpoofer).GetMethod(hookName, BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null || hook == null)
            return;

        try
        {
            var hm = new HarmonyMethod(hook);
            if (isPrefix)
                harmony.Patch(method, prefix: hm);
            else
                harmony.Patch(method, postfix: hm);

            Logger.Information("Patched {Type}.{Method} for HWID spoofing.", targetType.FullName, methodName);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to patch {Type}.{Method}", targetType.FullName, methodName);
        }
    }

    private static Type? FindType(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var found = assembly.GetType(fullName, throwOnError: false);
                if (found != null)
                    return found;
            }
            catch
            {
            }
        }

        return AccessTools.TypeByName(fullName);
    }

    private static byte[] ConvertToBytes(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return [];

        var cleaned = new string(hex.ToUpperInvariant().Where(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')).ToArray());
        if (cleaned.Length < 2)
            return [];

        if (cleaned.Length % 2 != 0)
            cleaned = cleaned[..^1];

        return Convert.FromHexString(cleaned);
    }

    private static void PostfixLegacy(ref byte[] __result)
    {
        if (_legacyBytes.Length == 0)
        {
            _legacyBytes = RandomNumberGenerator.GetBytes(32);
            Logger.Information("[HWID] Legacy HWID not provided, generated random value.");
        }

        __result = _legacyBytes;
    }

    private static void PostfixModern(ref byte[] __result)
    {
        if (_modernBytes.Length == 0)
        {
            _modernBytes = RandomNumberGenerator.GetBytes(32);
            Logger.Information("[HWID] Modern HWID not provided, generated random value.");
        }

        __result = [0, .. _modernBytes];
    }

    private static bool PrefixAdminInfo(ref Guid p)
    {
        if (string.IsNullOrWhiteSpace(_adminGuid))
            return true;

        if (Guid.TryParse(_adminGuid, out var spoofed))
            p = spoofed;

        return true;
    }
}

