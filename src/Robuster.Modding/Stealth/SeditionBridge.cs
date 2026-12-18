using System.Reflection;
using System.Runtime.CompilerServices;

namespace Robuster.Modding.Stealth;

public sealed record SeditionBindResult(Type? ContractType, IReadOnlyList<string> BoundFields)
{
    public bool Found => ContractType != null;
}

public static class SeditionBridge
{
    private const BindingFlags StaticPublicField = BindingFlags.Public | BindingFlags.Static;
    private const BindingFlags StaticNonPublicMethod = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly IRobusterLogger Logger = RobusterLog.ForContext(nameof(SeditionBridge));
    private static readonly ConditionalWeakTable<Assembly, SeditionBindResult> BoundResults = new();

    public static SeditionBindResult Bind(Assembly? assembly)
    {
        if (assembly == null) return new SeditionBindResult(null, []);
        if (BoundResults.TryGetValue(assembly, out var cached))
            return cached;

        using var _ = StealthManager.ForceHiddenCallerView();
        var seditionType = ResolveSeditionType(assembly);
        if (seditionType == null)
        {
            var empty = new SeditionBindResult(null, []);
            BoundResults.TryAdd(assembly, empty);
            return empty;
        }

        var bound = new List<string>();
        TryBind(seditionType, "hideDelegate", nameof(HideAssembly), bound);
        TryBind(seditionType, "hideManifestDelegate", nameof(ApplyFullManifest), bound);
        TryBind(seditionType, "hideSystemsDelegate", nameof(HideSystems), bound);
        TryBind(seditionType, "hideCompsDelegate", nameof(HideComponents), bound);
        TryBind(seditionType, "hideIocDelegate", nameof(HideIoc), bound);
        TryBind(seditionType, "hideCvarsDelegate", nameof(HideCvars), bound);
        TryBind(seditionType, "hideCommandsDelegate", nameof(HideCommands), bound);
        TryBind(seditionType, "hideStackNamesDelegate", nameof(HideStackNames), bound);
        TryBind(seditionType, "hideNamespacesDelegate", nameof(HideNamespaces), bound);
        TryBind(seditionType, "hideAssembliesDelegate", nameof(HideAssemblyNames), bound);
        TryBind(seditionType, "logDelegate", nameof(WriteSeditionLog), bound);

        if (bound.Count > 0)
            Logger.Information("Bound Sedition contract on {Assembly}: {Fields}", assembly.GetName().Name ?? "?", string.Join(", ", bound));

        var result = new SeditionBindResult(seditionType, bound);
        BoundResults.TryAdd(assembly, result);
        return result;
    }

    public static bool TryInvokeSubverterEntry(Assembly? assembly)
    {
        if (assembly == null) return false;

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
        catch (Exception ex)
        {
            Logger.Error("Failed to inspect types in {Assembly}: {ErrorType}: {Message}", assembly.GetName().Name ?? "unknown", ex.GetType().Name, ex.Message);
            return false;
        }

        var found = FindEntryMethod(types);
        if (found == null) return false;

        var (entryType, entry) = found.Value;
        try
        {
            entry.Invoke(null, null);
            Logger.Information("Invoked entry {Type}.{Method}", entryType.FullName ?? entryType.Name, entry.Name);
            return true;
        }
        catch (Exception ex)
        {
            var inner = ex is TargetInvocationException { InnerException: { } cause } ? cause : ex;
            Logger.Error("Entry {Type}.{Method} failed: {ErrorType}: {Message}", entryType.FullName ?? entryType.Name, entry.Name, inner.GetType().Name, inner.Message);
            return false;
        }
    }

    private static (Type Type, MethodInfo Method)? FindEntryMethod(Type[] types)
    {
        var candidates = types.Where(t => !t.IsInterface && (!t.IsAbstract || t.IsSealed)).ToArray();

        foreach (var type in candidates)
        {
            if (string.Equals(type.Name, "SubverterPatch", StringComparison.OrdinalIgnoreCase) ||
                InheritsFromNamedType(type, "SubverterPatch"))
            {
                var method = FindStaticParameterlessMethod(type, "Entry");
                if (method != null) return (type, method);
            }
        }

        string[] entryTypeNames = ["MarseyEntry", "ModEntry", "PatchEntry"];
        string[] entryMethodNames = ["Entry", "Initialize"];
        foreach (var typeName in entryTypeNames)
        {
            foreach (var type in candidates)
            {
                if (!string.Equals(type.Name, typeName, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var methodName in entryMethodNames)
                {
                    var method = FindStaticParameterlessMethod(type, methodName);
                    if (method != null) return (type, method);
                }
            }
        }

        string[] patchMethodNames = ["Entry", "Initialize", "Preload", "Patch", "Postload"];
        foreach (var type in candidates)
        {
            if (string.Equals(type.Name, "MarseyPatch", StringComparison.OrdinalIgnoreCase) ||
                InheritsFromNamedType(type, "MarseyPatch"))
            {
                foreach (var methodName in patchMethodNames)
                {
                    var method = FindStaticParameterlessMethod(type, methodName);
                    if (method != null) return (type, method);
                }
            }
        }

        return null;
    }

    private static MethodInfo? FindStaticParameterlessMethod(Type type, string methodName) =>
        type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);

    private static Type? ResolveSeditionType(Assembly assembly)
    {
        var exact = assembly.GetType("Sedition", throwOnError: false);
        if (exact != null) return exact;

        try
        {
            return assembly.GetTypes().FirstOrDefault(t =>
                !t.IsNested && string.Equals(t.Name, "Sedition", StringComparison.Ordinal));
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.FirstOrDefault(t =>
                t != null && !t.IsNested && string.Equals(t.Name, "Sedition", StringComparison.Ordinal));
        }
        catch
        {
            return null;
        }
    }

    private static bool InheritsFromNamedType(Type type, string baseName)
    {
        var cursor = type.BaseType;
        while (cursor != null)
        {
            if (string.Equals(cursor.Name, baseName, StringComparison.OrdinalIgnoreCase))
                return true;
            cursor = cursor.BaseType;
        }

        return false;
    }

    private static void TryBind(Type seditionType, string fieldName, string methodName, List<string> bound)
    {
        var field = seditionType.GetField(fieldName, StaticPublicField);
        if (field == null) return;

        var bridge = typeof(SeditionBridge).GetMethod(methodName, StaticNonPublicMethod);
        if (bridge == null) return;

        try
        {
            var created = Delegate.CreateDelegate(field.FieldType, bridge);
            field.SetValue(null, created);
            bound.Add(fieldName);
        }
        catch (Exception ex)
        {
            Logger.Warning("Failed binding Sedition field '{Field}': {Message}", fieldName, ex.Message);
        }
    }

    private static void HideAssembly(Assembly? asm)
    {
        if (asm != null)
            StealthManager.RegisterHiddenAssembly(asm);
    }

    private static void ApplyFullManifest(
        string[]? systems,
        string[]? comps,
        string[]? ioc,
        string[]? cvars,
        string[]? commands,
        string[]? stackNames)
    {
        var manifest = new HideManifest();
        if (systems != null) manifest.Systems.AddRange(systems);
        if (comps != null) manifest.Comps.AddRange(comps);
        if (ioc != null) manifest.Ioc.AddRange(ioc);
        if (cvars != null) manifest.Cvars.AddRange(cvars);
        if (commands != null) manifest.Commands.AddRange(commands);
        if (stackNames != null) manifest.StackNames.AddRange(stackNames);
        StealthManager.Apply(manifest);
    }

    private static void HideSystems(string[]? names)
    {
        if (names is { Length: > 0 })
            StealthManager.Apply(new HideManifest { Systems = [.. names] });
    }

    private static void HideComponents(string[]? names)
    {
        if (names is { Length: > 0 })
            StealthManager.Apply(new HideManifest { Comps = [.. names] });
    }

    private static void HideIoc(string[]? names)
    {
        if (names is { Length: > 0 })
            StealthManager.Apply(new HideManifest { Ioc = [.. names] });
    }

    private static void HideCvars(string[]? names)
    {
        if (names is { Length: > 0 })
            StealthManager.Apply(new HideManifest { Cvars = [.. names] });
    }

    private static void HideCommands(string[]? names)
    {
        if (names is { Length: > 0 })
            StealthManager.Apply(new HideManifest { Commands = [.. names] });
    }

    private static void HideStackNames(string[]? names)
    {
        if (names is { Length: > 0 })
            StealthManager.Apply(new HideManifest { StackNames = [.. names] });
    }

    private static void HideNamespaces(string[]? prefixes)
    {
        if (prefixes is { Length: > 0 })
            StealthManager.Apply(new HideManifest { TypePrefixes = [.. prefixes] });
    }

    private static void HideAssemblyNames(string[]? names)
    {
        if (names is { Length: > 0 })
            StealthManager.Apply(new HideManifest { AssemblyNames = [.. names] });
    }

    private static void WriteSeditionLog(string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            Logger.Information("[Sedition] {Message}", message);
    }
}

