using System.Collections.Concurrent;
using System.Reflection;

namespace Robuster.Modding.Stealth;

public static class TypeCloak
{
    private static readonly string[] ProtectedNamespacePrefixes =
    [
        "Robust",
        "Content",
        "Wizards",
        "Microsoft",
        "System",
        "HarmonyLib",
        "MonoMod",
        "Mono.Cecil"
    ];

    private static readonly ConcurrentDictionary<Type, byte> CloakedTypes = new();
    private static readonly ConcurrentDictionary<string, byte> CloakedNamespacePrefixes = new(StringComparer.Ordinal);
    private static volatile Type[] _cachedVisibleTypes = [];
    private static volatile bool _cacheActive;

    public static void CloakType(Type? type)
    {
        if (type == null) return;
        CloakedTypes.TryAdd(type, 0);
        InvalidateCache();
    }

    public static void CloakNamespacePrefix(string? namespacePrefix)
    {
        if (string.IsNullOrWhiteSpace(namespacePrefix)) return;
        CloakedNamespacePrefixes.TryAdd(namespacePrefix.Trim(), 0);
        InvalidateCache();
    }

    public static void CloakAssemblyTypes(Assembly? assembly, string? onlyNamespacePrefix = null)
    {
        if (assembly == null) return;

        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
        }
        catch
        {
            return;
        }

        foreach (var type in types)
        {
            var ns = type.Namespace;
            if (!string.IsNullOrEmpty(onlyNamespacePrefix))
            {
                if (ns != null && ns.StartsWith(onlyNamespacePrefix, StringComparison.Ordinal))
                    CloakedTypes.TryAdd(type, 0);
                continue;
            }

            if (ns != null && !IsProtectedNamespace(ns))
                CloakedTypes.TryAdd(type, 0);
        }

        InvalidateCache();
    }

    public static bool IsCloaked(Type? type)
    {
        if (type == null) return false;
        if (CloakedTypes.ContainsKey(type)) return true;

        var fullName = type.FullName;
        if (string.IsNullOrEmpty(fullName)) return false;

        foreach (var prefix in CloakedNamespacePrefixes.Keys)
        {
            if (fullName.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public static void EnableCache()
    {
        _cacheActive = true;
        InvalidateCache();
    }

    public static void InvalidateCache() => _cachedVisibleTypes = [];

    public static bool TryGetCachedTypes(out Type[] types)
    {
        var snapshot = _cachedVisibleTypes;
        if (_cacheActive && snapshot.Length > 0)
        {
            types = snapshot;
            return true;
        }

        types = [];
        return false;
    }

    public static void StoreCachedTypes(Type[] types)
    {
        if (_cacheActive && types.Length > 0)
            _cachedVisibleTypes = types;
    }

    public static IReadOnlyCollection<Type> GetCloakedTypesSnapshot() => CloakedTypes.Keys.ToArray();

    private static bool IsProtectedNamespace(string ns)
    {
        foreach (var prefix in ProtectedNamespacePrefixes)
        {
            if (ns.Equals(prefix, StringComparison.Ordinal) ||
                ns.StartsWith(prefix + ".", StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}

