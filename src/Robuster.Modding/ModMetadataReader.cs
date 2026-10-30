using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Robuster.Modding.Analysis;
using static Robuster.Modding.Analysis.MetadataHelper;
using static Robuster.Modding.Analysis.PatchHeuristics;

namespace Robuster.Modding;

public enum ModFormat
{
    Robuster,
    Marsey,
    Subverter,
    Harmony
}

public sealed record ModHookInfo(
    string PatchClass,
    string TargetType,
    string TargetMethod,
    string HookKind);

public sealed record ModDescriptor(
    string Id,
    string Name,
    string Version,
    string Description,
    string AssemblyPath,
    string? EntryPointType,
    ModFormat Format,
    int HarmonyPatchCount,
    IReadOnlyList<ModHookInfo>? Hooks = null)
{
    public IReadOnlyList<ModHookInfo> Hooks { get; init; } = Hooks ?? [];
}

public sealed record ModDiscoveryIssue(string AssemblyPath, string Message);

public sealed class ModMetadataReader
{
    public IReadOnlyList<ModDescriptor> Read(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) return [];
        var reader = pe.GetMetadataReader();
        if (!reader.IsAssembly) return [];

        var definition = reader.GetAssemblyDefinition();
        var assemblyName = reader.GetString(definition.Name);
        var fileNameWithoutExt = Path.GetFileNameWithoutExtension(assemblyPath);
        if (IsExcludedDependency(assemblyName) || IsExcludedDependency(fileNameWithoutExt)) return [];

        var version = definition.Version.ToString();
        var assemblyTitle = ReadAssemblyString(reader, "AssemblyTitleAttribute") ?? assemblyName;
        var assemblyDescription = ReadAssemblyString(reader, "AssemblyDescriptionAttribute") ?? "";
        var hooks = ExtractHarmonyHooks(reader);
        var patchCount = Math.Max(hooks.Count, CountHarmonyPatches(reader));
        var modernTypes = reader.TypeDefinitions.Where(handle => IsConcrete(reader.GetTypeDefinition(handle)) &&
            ImplementsModContract(reader, handle, [])).ToArray();

        if (modernTypes.Length > 0)
        {
            return modernTypes.Select(handle =>
            {
                var type = reader.GetTypeDefinition(handle);
                var typeName = FullTypeName(reader, handle);
                var title = modernTypes.Length == 1 ? assemblyTitle : reader.GetString(type.Name);
                return CreateDescriptor(assemblyPath, typeName, assemblyName, title, version, assemblyDescription, ModFormat.Robuster, patchCount, hooks);
            }).ToArray();
        }

        var legacyTypes = reader.TypeDefinitions.Where(handle => IsLegacyMarker(reader, handle)).ToArray();
        if (legacyTypes.Length > 1) throw new InvalidDataException("Сборка содержит несколько маркеров Marsey/Subverter. Формат патча неоднозначен.");
        if (legacyTypes.Length == 1)
        {
            var handle = legacyTypes[0];
            var type = reader.GetTypeDefinition(handle);
            var format = reader.GetString(type.Name).Equals("MarseyPatch", StringComparison.OrdinalIgnoreCase) ? ModFormat.Marsey : ModFormat.Subverter;
            var name = ReadStringConstant(reader, type, "Name") ?? assemblyTitle;
            var description = ReadStringConstant(reader, type, "Description") ?? assemblyDescription;
            return [CreateDescriptor(assemblyPath, FullTypeName(reader, handle), assemblyName, name, version, description, format, patchCount, hooks)];
        }

        return patchCount > 0
            ? [CreateDescriptor(assemblyPath, null, assemblyName, assemblyTitle, version, assemblyDescription, ModFormat.Harmony, patchCount, hooks)]
            : [];
    }

    private static ModDescriptor CreateDescriptor(string path, string? typeName, string assemblyName, string title,
        string version, string description, ModFormat format, int patchCount, IReadOnlyList<ModHookInfo> hooks)
    {
        path = Path.GetFullPath(path);
        var identity = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity + "|" + typeName)))[..16].ToLowerInvariant();
        var id = $"{format.ToString().ToLowerInvariant()}.{assemblyName.ToLowerInvariant()}.{hash}";
        return new ModDescriptor(id, title, version, description, path, typeName, format, patchCount, hooks);
    }

    private static readonly Dictionary<string, string> HookKinds = new()
    {
        ["HarmonyLib.HarmonyPrefix"] = "Prefix",
        ["HarmonyLib.HarmonyPostfix"] = "Postfix",
        ["HarmonyLib.HarmonyTranspiler"] = "Transpiler",
        ["HarmonyLib.HarmonyFinalizer"] = "Finalizer"
    };

    private static List<ModHookInfo> ExtractHarmonyHooks(MetadataReader reader)
    {
        var hooks = new List<ModHookInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(typeHandle);
            var simpleName = reader.GetString(type.Name);
            if (simpleName.StartsWith("<") || simpleName is "MarseyPatch" or "SubverterPatch" or "IRobusterMod") continue;
            if ((type.Attributes & System.Reflection.TypeAttributes.Interface) != 0) continue;
            if (IsDelegate(reader, type)) continue;

            var patchClassName = FullTypeName(reader, typeHandle);
            var (classTargetType, classTargetMethod) = ("", "");
            bool hasTypeHarmonyPatch = false;

            foreach (var attrHandle in type.GetCustomAttributes())
            {
                var attr = reader.GetCustomAttribute(attrHandle);
                if (AttributeTypeName(reader, attr) != "HarmonyLib.HarmonyPatch") continue;
                hasTypeHarmonyPatch = true;
                (classTargetType, classTargetMethod) = ReadPatchTargets(ReadCustomAttributeStrings(reader, attr));
            }

            var isPatchClass = hasTypeHarmonyPatch ||
                               (simpleName.EndsWith("Patch", StringComparison.OrdinalIgnoreCase) && !simpleName.EndsWith("Dispatch", StringComparison.OrdinalIgnoreCase)) ||
                               simpleName.EndsWith("Hook", StringComparison.OrdinalIgnoreCase);

            var methodHooksAdded = 0;
            foreach (var methodHandle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                var methodName = reader.GetString(method.Name);
                if (methodName.StartsWith("<") || methodName is ".ctor" or ".cctor") continue;

                var (methodTargetType, methodTargetMethod) = (classTargetType, classTargetMethod);
                var hookKind = "Patch";
                bool hasMethodHarmonyAttr = false;

                foreach (var attrHandle in method.GetCustomAttributes())
                {
                    var attr = reader.GetCustomAttribute(attrHandle);
                    var attrType = AttributeTypeName(reader, attr);
                    if (attrType == "HarmonyLib.HarmonyPatch")
                    {
                        hasMethodHarmonyAttr = true;
                        (methodTargetType, methodTargetMethod) = ReadPatchTargets(ReadCustomAttributeStrings(reader, attr));
                    }
                    else if (HookKinds.TryGetValue(attrType, out var kind))
                    {
                        hasMethodHarmonyAttr = true;
                        hookKind = kind;
                    }
                }

                if (!hasMethodHarmonyAttr && !(isPatchClass && IsRecognizedHookMethod(methodName))) continue;

                hookKind = DetermineHookKind(methodName, hookKind);
                var tType = methodTargetType.Length > 0 ? methodTargetType : InferTargetType(simpleName, classTargetType);
                var tMethod = methodTargetMethod.Length > 0 && methodTargetMethod != "*"
                    ? methodTargetMethod
                    : InferTargetMethod(methodName, tType, classTargetMethod);

                if (!seen.Add($"{patchClassName}|{tType}|{tMethod}|{hookKind}")) continue;

                hooks.Add(new ModHookInfo(patchClassName, tType, tMethod, hookKind));
                methodHooksAdded++;
            }

            if (methodHooksAdded == 0 && (hasTypeHarmonyPatch || (isPatchClass && HasStaticPatchMethod(reader, type))))
            {
                var tType = InferTargetType(simpleName, classTargetType);
                var tMethod = InferTargetMethod("Patch", tType, classTargetMethod);
                if (seen.Add($"{patchClassName}|{tType}|{tMethod}|Patch"))
                    hooks.Add(new ModHookInfo(patchClassName, tType, tMethod, "Patch"));
            }
        }
        return hooks;
    }

    private static (string TargetType, string TargetMethod) ReadPatchTargets(List<string> strings) => strings.Count switch
    {
        >= 2 => (CleanTypeName(strings[0]), strings[1]),
        1 => strings[0].Contains('.') ? (CleanTypeName(strings[0]), "") : ("", strings[0]),
        _ => ("", "")
    };

    public static bool IsExcludedDependency(string? name) => DependencyFilter.IsExcluded(name);
}
