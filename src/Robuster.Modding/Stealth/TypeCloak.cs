using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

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

    private sealed class CachedAssemblyTypes(long version, Type[] types)
    {
        public long Version { get; } = version;
        public Type[] Types { get; } = types;
    }

    private static readonly ConcurrentDictionary<Type, byte> CloakedTypes = new();
    private static readonly ConcurrentDictionary<Assembly, byte> CloakedAssemblies = new();
    private static readonly ConcurrentDictionary<string, byte> CloakedNamespacePrefixes = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<Assembly, CachedAssemblyTypes> PerAssemblyCache = new();
    private static long _cacheVersion;
    private static volatile bool _cacheActive;

    public static void CloakType(Type? type)
    {
        if (type == null) return;
        CloakedTypes.TryAdd(type, 0);
        CloakedAssemblies.TryAdd(type.Assembly, 0);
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

        using var _ = StealthManager.ForceHiddenCallerView();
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

        var added = false;
        foreach (var type in types)
        {
            var ns = type.Namespace;
            if (!string.IsNullOrEmpty(onlyNamespacePrefix))
            {
                if (ns != null && ns.StartsWith(onlyNamespacePrefix, StringComparison.Ordinal))
                {
                    CloakedTypes.TryAdd(type, 0);
                    added = true;
                }
                continue;
            }

            if (ns != null && !IsProtectedNamespace(ns))
            {
                CloakedTypes.TryAdd(type, 0);
                added = true;
            }
        }

        if (added)
            CloakedAssemblies.TryAdd(assembly, 0);

        InvalidateCache();
    }

    public static bool HasAssemblyRules(Assembly? assembly) =>
        (assembly != null && CloakedAssemblies.ContainsKey(assembly)) || !CloakedNamespacePrefixes.IsEmpty;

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

    public static void InvalidateCache() => Interlocked.Increment(ref _cacheVersion);

    public static bool TryGetCachedTypes(Assembly? assembly, out Type[] types)
    {
        if (_cacheActive && assembly != null && PerAssemblyCache.TryGetValue(assembly, out var entry) &&
            entry.Version == Volatile.Read(ref _cacheVersion))
        {
            types = entry.Types;
            return true;
        }

        types = [];
        return false;
    }

    public static void StoreCachedTypes(Assembly? assembly, Type[] types)
    {
        if (_cacheActive && assembly != null)
            PerAssemblyCache.AddOrUpdate(assembly, new CachedAssemblyTypes(Volatile.Read(ref _cacheVersion), types));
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

