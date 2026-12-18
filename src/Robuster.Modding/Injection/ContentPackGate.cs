using System.Reflection;
using Robuster.Modding.Analysis;

namespace Robuster.Modding.Injection;

/// <summary>
/// Talks to Robust's ModLoader through reflection so Robuster does not compile against a specific engine build.
/// Feeds armed patch DLLs after content modules exist, and answers assembly probes from the content load context.
/// </summary>
public static class ContentPackGate
{
    private static readonly BindingFlags InstanceLookup =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static IReadOnlyList<string> SearchDirectories { get; private set; } = [];

    public static void SetSearchDirectories(IEnumerable<string> directories)
    {
        SearchDirectories = directories
            .Where(dir => !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<MethodInfo> FindModuleEntryMethods(Type loaderType)
    {
        var methods = new List<MethodInfo>();
        foreach (var method in loaderType.GetMethods(InstanceLookup))
        {
            if (!method.Name.StartsWith("TryLoadModules", StringComparison.Ordinal))
                continue;
            if (method.ReturnType != typeof(bool))
                continue;
            methods.Add(method);
        }

        return methods;
    }

    public static void WireAssemblyLookups(object modLoader)
    {
        ArgumentNullException.ThrowIfNull(modLoader);
        var type = modLoader.GetType();

        var extraLoad = type.GetEvent("ExtraModuleLoaders", InstanceLookup);
        extraLoad ??= type.GetInterfaces()
            .Select(iface => iface.GetEvent("ExtraModuleLoaders", InstanceLookup))
            .FirstOrDefault(evt => evt != null);
        if (extraLoad?.EventHandlerType != null)
        {
            var sink = typeof(ContentPackGate).GetMethod(nameof(ResolveFromArmedFolders), BindingFlags.Public | BindingFlags.Static)!;
            extraLoad.AddEventHandler(modLoader, Delegate.CreateDelegate(extraLoad.EventHandlerType, sink));
        }

        var verifier = type.GetProperty("VerifierExtraLoadHandler", InstanceLookup)
                       ?? type.GetInterfaces()
                           .Select(iface => iface.GetProperty("VerifierExtraLoadHandler", InstanceLookup))
                           .FirstOrDefault(prop => prop != null);
        if (verifier is { CanWrite: true } && verifier.PropertyType == typeof(Func<string, Stream?>))
            verifier.SetValue(modLoader, (Func<string, Stream?>)OpenFromArmedFolders);
    }

    public static bool TryInitLoadedAssembly(object modLoader, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(modLoader);
        ArgumentNullException.ThrowIfNull(assembly);

        var cursor = modLoader.GetType();
        while (cursor != null)
        {
            var initMod = cursor.GetMethod("InitMod", InstanceLookup, null, [typeof(Assembly)], null);
            if (initMod != null)
            {
                initMod.Invoke(modLoader, [assembly]);
                return true;
            }
            cursor = cursor.BaseType;
        }

        return false;
    }

    public static bool TryFeedDiskAssembly(object modLoader, string diskPath)
    {
        ArgumentNullException.ThrowIfNull(modLoader);
        if (string.IsNullOrWhiteSpace(diskPath) || !File.Exists(diskPath))
            return false;

        var type = modLoader.GetType();
        MethodInfo? stringLoad = null;
        MethodInfo? streamLoad = null;
        foreach (var method in type.GetMethods(InstanceLookup))
        {
            if (method.Name != "LoadGameAssembly") continue;
            var parameters = method.GetParameters();
            if (parameters.Length == 0) continue;
            if (parameters[0].ParameterType == typeof(string))
                stringLoad ??= method;
            else if (typeof(Stream).IsAssignableFrom(parameters[0].ParameterType))
                streamLoad ??= method;
        }

        if (stringLoad != null)
        {
            InvokeLoad(modLoader, stringLoad, diskPath);
            return true;
        }

        if (streamLoad != null)
        {
            using var file = File.OpenRead(diskPath);
            var copy = new MemoryStream();
            file.CopyTo(copy);
            copy.Position = 0;
            InvokeLoad(modLoader, streamLoad, copy);
            return true;
        }

        return false;
    }

    public static Assembly? ResolveFromArmedFolders(AssemblyName name) =>
        CompanionAssemblies.Resolve(name, SearchDirectories);

    public static Stream? OpenFromArmedFolders(string fileName) =>
        CompanionAssemblies.Open(fileName, SearchDirectories);

    private static void InvokeLoad(object modLoader, MethodInfo method, object firstArgument)
    {
        var parameters = method.GetParameters();
        var arguments = new object?[parameters.Length];
        arguments[0] = firstArgument;
        for (var i = 1; i < parameters.Length; i++)
        {
            if (parameters[i].ParameterType == typeof(bool))
                arguments[i] = true;
            else if (parameters[i].HasDefaultValue)
                arguments[i] = parameters[i].DefaultValue;
        }

        method.Invoke(modLoader, arguments);
    }
}
