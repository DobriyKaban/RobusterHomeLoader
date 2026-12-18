using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

namespace Robuster.Modding.Stealth;

public static class StealthPatches
{
    private static readonly ConcurrentDictionary<Type, Delegate> MoveNextInvokers = new();
    [ThreadStatic] private static bool _inUiMoveNext;

    private delegate bool StructMoveNext<TEnum>(ref TEnum enumerator);
    public static void Lie<T>(ref T __result)
    {
        __result = __result switch
        {
            Assembly[] assemblies => (T)(object)StealthManager.LyingDomain(assemblies),
            IReadOnlyList<Assembly> readOnlyAsms => (T)(object)StealthManager.LyingReflection(readOnlyAsms),
            IEnumerable<Assembly> assemblyEnumerable => (T)(object)StealthManager.LyingContext(assemblyEnumerable),
            IEnumerable<AssemblyLoadContext> loadContexts => (T)(object)StealthManager.LyingManifest(loadContexts),
            AssemblyName[] assemblyNames => (T)(object)StealthManager.LyingReference(assemblyNames),
            Type[] types => (T)(object)StealthManager.LyingTyper(types),
            IEnumerable<TypeInfo> typeInfos => (T)(object)StealthManager.LyingDefinedTypes(typeInfos),
            _ => __result
        };
    }

    public static void LieReflection(ref IReadOnlyList<Assembly> __result)
    {
        if (__result != null)
            __result = StealthManager.LyingReflection(__result);
    }

    public static void LieFindAllTypes(ref IEnumerable<Type> __result)
    {
        if (__result != null)
            __result = StealthManager.LyingFindAllTypes(__result);
    }

    public static void LieDefinedTypes(ref IEnumerable<TypeInfo> __result)
    {
        if (__result != null)
            __result = StealthManager.LyingDefinedTypes(__result);
    }

    public static void LieGetType(ref Type? __result, object[] __args)
    {
        __result = StealthManager.LyingGetType(__result);
    }

    public static void LieTryLooseGetType(ref bool __result, ref Type? __1, string? __0)
    {
        if (!__result || __1 == null) return;
        var filtered = StealthManager.LyingGetType(__1);
        if (filtered == null)
        {
            __1 = null;
            __result = false;
        }
    }

    public static void LieLocation(ref string __result, Assembly __instance)
    {
        __result = StealthManager.LyingLocation(__result, __instance);
    }

    public static void LieStackTrace(ref string __result)
    {
        if (!string.IsNullOrEmpty(__result))
            __result = StealthManager.LyingStackTrace(__result);
    }

    public static void LieExceptionStackTrace(ref string? __result)
    {
        if (!string.IsNullOrEmpty(__result))
            __result = StealthManager.LyingStackTrace(__result);
    }

    public static void LieEnvironmentVariable(ref string? __result, string? __0)
    {
        __result = StealthManager.LyingEnvironmentVariable(__result, __0);
    }

    public static void CaptureRegisteredCVar(string? __0)
    {
        if (!string.IsNullOrWhiteSpace(__0) && StealthManager.FromHidden())
            StealthManager.RegisterHiddenCVar(__0);
    }

    public static void LieComponents<T>(ref IEnumerable<T> __result)
    {
        if (__result != null)
            __result = StealthManager.LyingComponents(__result);
    }

    public static void LieUiChildMoveNext<TEnum>(ref TEnum __instance, ref bool __result)
    {
        if (!__result || _inUiMoveNext || StealthManager.Level == StealthLevel.Disabled)
            return;

        if (StealthManager.FromHidden() || !StealthManager.FromContentAssembly())
            return;

        var currentProp = typeof(TEnum).GetProperty("Current", BindingFlags.Public | BindingFlags.Instance);
        if (currentProp == null) return;

        var currentObj = currentProp.GetValue(__instance);
        if (currentObj == null || !StealthManager.IsHiddenType(currentObj.GetType()))
            return;

        var invoker = (StructMoveNext<TEnum>)MoveNextInvokers.GetOrAdd(typeof(TEnum), static t => BuildMoveNextDelegate<TEnum>(t));

        _inUiMoveNext = true;
        try
        {
            while (__result)
            {
                currentObj = currentProp.GetValue(__instance);
                if (currentObj == null || !StealthManager.IsHiddenType(currentObj.GetType()))
                    break;
                __result = invoker(ref __instance);
            }
        }
        finally
        {
            _inUiMoveNext = false;
        }
    }

    private static StructMoveNext<TEnum> BuildMoveNextDelegate<TEnum>(Type enumType)
    {
        var moveNext = enumType.GetMethod("MoveNext", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)!;
        var dm = new DynamicMethod(
            "RobusterUiMoveNext_" + enumType.Name,
            typeof(bool),
            [enumType.MakeByRefType()],
            enumType.Module,
            skipVisibility: true);
        var il = dm.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, moveNext);
        il.Emit(OpCodes.Ret);
        return dm.CreateDelegate<StructMoveNext<TEnum>>();
    }

    public static void LieTypeAssembly(ref Assembly __result, Type __instance)
    {
        if (__result != null && __instance != null)
            __result = StealthManager.LyingTypeAssembly(__result, __instance);
    }

    public static void LieModLoader(ref IEnumerable<Assembly> __result)
    {
        if (__result != null)
            __result = StealthManager.LyingModLoader(__result);
    }

    public static void LieContentFindFiles(ref object __result, object[] __args)
    {
        if (__result == null || StealthManager.Level == StealthLevel.Disabled || StealthManager.FromHidden())
            return;

        string? pathStr = null;
        if (__args is { Length: > 0 } && __args[0] != null)
            pathStr = __args[0] as string ?? __args[0].ToString();

        if (string.IsNullOrEmpty(pathStr)) return;
        if (!pathStr.StartsWith("/Assemblies", StringComparison.OrdinalIgnoreCase) &&
            !pathStr.StartsWith("/EnginePatches", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            if (__result is not IEnumerable enumerable) return;
            var elementType = ExtractElementType(__result.GetType());
            if (elementType == null) return;

            var listType = typeof(List<>).MakeGenericType(elementType);
            var list = (IList)Activator.CreateInstance(listType)!;
            var blocked = 0;

            foreach (var item in enumerable)
            {
                if (item == null) continue;
                if (ShouldKeepResource(item))
                    list.Add(item);
                else
                    blocked++;
            }

            if (blocked > 0)
            {
                StealthManager.RecordContentFilesFiltered(blocked);
                __result = list;
            }
        }
        catch
        {
        }
    }

    public static void LieTypeList(ref IEnumerable<Type> __result)
    {
        if (__result != null)
            __result = StealthManager.LyingTypeList(__result);
    }

    public static void LieCvars(ref IEnumerable<string> __result)
    {
        if (__result != null)
            __result = StealthManager.LyingCvars(__result);
    }

    public static void LieCommands(ref object __result)
    {
        if (__result == null || !StealthManager.AnyHiddenCommands()) return;

        try
        {
            Type? kType = null, vType = null;
            foreach (var iface in __result.GetType().GetInterfaces())
            {
                if (iface.IsGenericType &&
                    (iface.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) ||
                     iface.GetGenericTypeDefinition() == typeof(IDictionary<,>)))
                {
                    var args = iface.GetGenericArguments();
                    kType = args[0];
                    vType = args[1];
                    break;
                }
            }

            if (kType != typeof(string) || vType == null) return;
            if (__result is not IEnumerable entries) return;

            var newDictType = typeof(Dictionary<,>).MakeGenericType(kType, vType);
            var newDict = (IDictionary)Activator.CreateInstance(newDictType)!;

            PropertyInfo? keyProp = null, valProp = null;
            var removed = 0;

            foreach (var entry in entries)
            {
                if (entry == null) continue;
                if (keyProp == null)
                {
                    var et = entry.GetType();
                    keyProp = et.GetProperty("Key");
                    valProp = et.GetProperty("Value");
                    if (keyProp == null || valProp == null) return;
                }

                var key = keyProp.GetValue(entry) as string;
                if (key != null && StealthManager.IsHiddenCommand(key))
                {
                    removed++;
                    continue;
                }

                newDict[key!] = valProp!.GetValue(entry);
            }

            if (removed > 0)
                __result = newDict;
        }
        catch
        {
        }
    }

    private static bool ShouldKeepResource(object resource)
    {
        try
        {
            var type = resource.GetType();
            var fnameProp = type.GetProperty("FilenameWithoutExtension");
            var extProp = type.GetProperty("Extension");

            string? nameWithoutExt;
            string? ext;
            if (fnameProp != null && extProp != null)
            {
                nameWithoutExt = fnameProp.GetValue(resource) as string;
                ext = extProp.GetValue(resource) as string;
            }
            else
            {
                var raw = resource.ToString() ?? "";
                nameWithoutExt = Path.GetFileNameWithoutExtension(raw);
                ext = Path.GetExtension(raw).TrimStart('.');
            }

            if (string.IsNullOrEmpty(nameWithoutExt)) return true;
            if (!string.Equals(ext, "dll", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(ext, "pdb", StringComparison.OrdinalIgnoreCase))
                return true;

            return !StealthManager.IsHiddenName(nameWithoutExt);
        }
        catch
        {
            return true;
        }
    }

    private static Type? ExtractElementType(Type collectionType)
    {
        if (collectionType.IsArray) return collectionType.GetElementType();
        foreach (var iface in collectionType.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                return iface.GetGenericArguments()[0];
        }
        return null;
    }
}
