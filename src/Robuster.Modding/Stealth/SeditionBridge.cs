using System.Reflection;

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

    public static SeditionBindResult Bind(Assembly? assembly)
    {
        if (assembly == null) return new SeditionBindResult(null, []);

        var seditionType = ResolveSeditionType(assembly);
        if (seditionType == null)
            return new SeditionBindResult(null, []);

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

        return new SeditionBindResult(seditionType, bound);
    }

    public static bool TryInvokeSubverterEntry(Assembly? assembly)
    {
        if (assembly == null) return false;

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
            return false;
        }

        foreach (var type in types)
        {
            if (type.IsInterface || type.IsAbstract) continue;
            var isSubverter = string.Equals(type.Name, "SubverterPatch", StringComparison.OrdinalIgnoreCase) ||
                              InheritsFromNamedType(type, "SubverterPatch");
            if (!isSubverter) continue;

            var entry = type.GetMethod("Entry", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (entry == null) continue;

            entry.Invoke(null, null);
            Logger.Information("Invoked Subverter Entry on {Type}", type.FullName ?? type.Name);
            return true;
        }

        return false;
    }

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

