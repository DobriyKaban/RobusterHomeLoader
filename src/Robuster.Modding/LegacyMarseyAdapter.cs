using System.Reflection;
using HarmonyLib;

namespace Robuster.Modding;

/// <summary>
/// Adapts legacy Marsey / MusyaLoader patch assemblies to the IRobusterMod contract.
/// </summary>
public class LegacyMarseyAdapter : IRobusterMod
{
    private const BindingFlags MemberFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private readonly Assembly _assembly;
    private readonly Type _patchType;
    private readonly IRobusterLogger _logger = RobusterLog.ForContext<LegacyMarseyAdapter>();

    public string Id { get; }
    public string Name { get; }
    public string Version { get; }
    public string Description { get; }
    public bool IsEnabled { get; set; } = true;
    public bool IsPreloadOnly { get; }

    public LegacyMarseyAdapter(Assembly assembly, Type patchType)
    {
        _assembly = assembly;
        _patchType = patchType;

        var asmName = assembly.GetName();
        Id = "marsey." + (asmName.Name ?? patchType.Name).ToLowerInvariant();
        Version = asmName.Version?.ToString() ?? "1.0.0";

        Name = ReadStaticField<string>("Name") ?? ReadStaticProperty<string>("Name") ?? asmName.Name ?? patchType.Name;
        Description = ReadStaticField<string>("Description") ?? ReadStaticProperty<string>("Description") ?? "Legacy Marsey patch mod";
        IsPreloadOnly = ReadStaticField<bool>("preload") || ReadStaticField<bool>("Preload");
    }

    public void OnPreload(IModContext context)
    {
        _logger.Information("Executing OnPreload for legacy Marsey mod: {Name}", Name);
        Robuster.Modding.Stealth.StealthManager.RegisterHiddenAssembly(_assembly);
        Robuster.Modding.Stealth.SeditionBridge.Bind(_assembly);
        AssignTargets(context);
        InvokeStaticMethod(_patchType, "Preload");
        InvokeStaticMethod(_patchType, "Patch");
    }

    public void OnEngineLoaded(IModContext context)
    {
        if (IsPreloadOnly) return;
        _logger.Information("Executing OnEngineLoaded for legacy Marsey mod: {Name}", Name);
        AssignTargets(context);
        InvokeStaticMethod(_patchType, "Postload");
        InvokeStaticMethod(_patchType, "Initialize");
    }

    private void AssignTargets(IModContext context)
    {
        try
        {
            foreach (var field in _patchType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (field.FieldType != typeof(Assembly)) continue;
                var name = field.Name.ToLowerInvariant();
                if (name.Contains("client") && context.RobClientAssembly != null)
                    field.SetValue(null, context.RobClientAssembly);
                else if (name.Contains("shared") && context.RobSharedAssembly != null)
                    field.SetValue(null, context.RobSharedAssembly);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to assign target assemblies for legacy patch {Type}", _patchType.Name);
        }
    }

    private static void InvokeStaticMethod(Type type, string methodName)
    {
        try
        {
            var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (method != null && method.GetParameters().Length == 0)
                method.Invoke(null, null);
        }
        catch (Exception ex)
        {
            RobusterLog.ForContext("LegacyMarseyAdapter").Error(ex, "Failed invoking method {Method} on legacy patch {Type}", methodName, type.Name);
        }
    }

    private T? ReadStaticField<T>(string name)
    {
        var field = _patchType.GetField(name, MemberFlags);
        return field is { IsStatic: true } && field.GetValue(null) is T value ? value : default;
    }

    private T? ReadStaticProperty<T>(string name)
    {
        var prop = _patchType.GetProperty(name, MemberFlags);
        return prop?.GetGetMethod() is { IsStatic: true } && prop.GetValue(null) is T value ? value : default;
    }
}
