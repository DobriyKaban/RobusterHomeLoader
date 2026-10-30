using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;

namespace Robuster.Modding.Stealth;

/// <summary>
/// Handles critical early-stage engine hooks:
/// 1. GameController static constructor bypass (anti-Harmony fail-fast evasion).
/// 2. Lifecycle detection via BaseModLoader.BroadcastRunLevel.
/// 3. Stealth reflection & registry hooking.
/// 4. Optional server redial jammer.
/// </summary>
public static class SentryPatcher
{
    private static readonly IRobusterLogger Logger = RobusterLog.ForContext(nameof(SentryPatcher));
    private static Action? _onEngineInitCallback;
    private static bool _engineInitFired;

    public static void PatchGameControllerEarly(Harmony harmony, Assembly? clientAssembly)
    {
        try
        {
            Type? gcType = null;
            if (clientAssembly != null)
            {
                gcType = clientAssembly.GetType("Robust.Client.GameController");
            }
            gcType ??= AccessTools.TypeByName("Robust.Client.GameController");

            if (gcType == null)
            {
                Logger.Warning("GameController type not found; skipping early cctor bypass.");
                return;
            }

            var typeInitializer = gcType.TypeInitializer;
            if (typeInitializer == null)
            {
                Logger.Information("GameController has no static constructor (.cctor). Bypass not required.");
                return;
            }

            var prefix = typeof(SentryPatcher).GetMethod(nameof(PrefixBypass), BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
            {
                Logger.Warning("PrefixBypass method not found.");
                return;
            }

            harmony.Patch(typeInitializer, prefix: new HarmonyMethod(prefix));
            Logger.Information("Applied anti-Harmony bypass on GameController static constructor.");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to apply GameController static constructor bypass.");
        }
    }

    public static void PatchModLoader(Harmony harmony, Action onInitCallback)
    {
        _onEngineInitCallback = onInitCallback;
        try
        {
            var epType = AccessTools.TypeByName("Robust.Shared.ContentPack.BaseModLoader");
            var method = AccessTools.Method(epType, "BroadcastRunLevel");
            if (method == null)
            {
                Logger.Warning("BaseModLoader.BroadcastRunLevel not found.");
                return;
            }

            var prefix = typeof(SentryPatcher).GetMethod(nameof(PrefixBroadcastRunLevel), BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(method, prefix: new HarmonyMethod(prefix));
            Logger.Information("Installed BaseModLoader.BroadcastRunLevel lifecycle hook.");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to install BaseModLoader.BroadcastRunLevel hook.");
        }
    }

    public static void PatchStealth(Harmony harmony)
    {
        try
        {
            // 1. AppDomain.GetAssemblies()
            var getAssemblies = typeof(AppDomain).GetMethod(nameof(AppDomain.GetAssemblies), Type.EmptyTypes);
            PatchGeneric(harmony, getAssemblies, typeof(Assembly[]));

            // 2. AssemblyLoadContext.Assemblies
            var alcAssemblies = typeof(AssemblyLoadContext).GetProperty("Assemblies")?.GetGetMethod();
            PatchGeneric(harmony, alcAssemblies, typeof(IEnumerable<Assembly>));

            // 3. Assembly.GetTypes()
            var getTypes = typeof(Assembly).GetMethod(nameof(Assembly.GetTypes), Type.EmptyTypes);
            PatchGeneric(harmony, getTypes, typeof(Type[]));

            // 4. Assembly.DefinedTypes
            var definedTypes = typeof(Assembly).GetProperty("DefinedTypes")?.GetGetMethod();
            if (definedTypes != null)
            {
                var lieDefinedTypes = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieDefinedTypes));
                harmony.Patch(definedTypes, postfix: new HarmonyMethod(lieDefinedTypes));
            }

            // 5. Type.GetType(string...)
            var lieGetType = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieGetType));
            if (lieGetType != null)
            {
                Type[][] signatures =
                [
                    [typeof(string)],
                    [typeof(string), typeof(bool)],
                    [typeof(string), typeof(bool), typeof(bool)]
                ];

                foreach (var sig in signatures)
                {
                    var target = typeof(Type).GetMethod(nameof(Type.GetType), BindingFlags.Public | BindingFlags.Static, null, sig, null);
                    if (target != null)
                    {
                        harmony.Patch(target, postfix: new HarmonyMethod(lieGetType));
                    }
                }
            }

            // 6. Assembly.Location
            var asmLocation = typeof(Assembly).GetProperty("Location")?.GetGetMethod();
            if (asmLocation != null)
            {
                var lieLoc = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieLocation));
                harmony.Patch(asmLocation, postfix: new HarmonyMethod(lieLoc));
            }

            // 7. Environment.StackTrace & Exception.StackTrace
            var envStack = typeof(Environment).GetProperty("StackTrace")?.GetGetMethod();
            if (envStack != null)
            {
                var lieStack = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieStackTrace));
                harmony.Patch(envStack, postfix: new HarmonyMethod(lieStack));
            }

            var exStack = typeof(Exception).GetProperty("StackTrace")?.GetGetMethod();
            if (exStack != null)
            {
                var lieExStack = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieExceptionStackTrace));
                harmony.Patch(exStack, postfix: new HarmonyMethod(lieExStack));
            }

            // 8. Type.Assembly
            var typeAsm = typeof(Type).GetProperty("Assembly")?.GetGetMethod();
            if (typeAsm != null)
            {
                var lieTypeAsm = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieTypeAssembly));
                harmony.Patch(typeAsm, postfix: new HarmonyMethod(lieTypeAsm));
            }

            Logger.Information("Installed core Stealth reflection filters.");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to apply core Stealth reflection patches.");
        }
    }

    public static void PatchEngineStealth(Harmony harmony, Assembly? robustShared)
    {
        robustShared ??= AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Robust.Shared");

        if (robustShared == null)
        {
            Logger.Warning("Robust.Shared not loaded; skipping engine stealth patches.");
            return;
        }

        try
        {
            // 1. ReflectionManager
            var refManType = robustShared.GetType("Robust.Shared.Reflection.ReflectionManager");
            if (refManType != null)
            {
                var asmProp = refManType.GetProperty("Assemblies")?.GetGetMethod();
                if (asmProp != null)
                {
                    var lieRef = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieReflection));
                    harmony.Patch(asmProp, postfix: new HarmonyMethod(lieRef));
                }

                var findAll = refManType.GetMethod("FindAllTypes", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (findAll != null)
                {
                    var lieFind = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieFindAllTypes));
                    harmony.Patch(findAll, postfix: new HarmonyMethod(lieFind));
                }

                var lieLoose = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieTryLooseGetType));
                if (lieLoose != null)
                {
                    foreach (var m in refManType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (m.Name == "TryLooseGetType" && m.ReturnType == typeof(bool))
                        {
                            harmony.Patch(m, postfix: new HarmonyMethod(lieLoose));
                        }
                    }
                }
            }

            // 2. BaseModLoader.LoadedModules
            var baseModLoader = robustShared.GetType("Robust.Shared.ContentPack.BaseModLoader");
            var loadedModules = baseModLoader?.GetProperty("LoadedModules", BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic)?.GetGetMethod(true);
            if (loadedModules != null)
            {
                var lieMod = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieModLoader));
                harmony.Patch(loadedModules, postfix: new HarmonyMethod(lieMod));
            }

            // 3. ResourceManager.ContentFindFiles
            var resMan = robustShared.GetType("Robust.Shared.ContentPack.ResourceManager");
            if (resMan != null)
            {
                var lieContent = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieContentFindFiles));
                if (lieContent != null)
                {
                    foreach (var m in resMan.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic)
                        .Where(m => m.Name == "ContentFindFiles" && m.DeclaringType == resMan))
                    {
                        harmony.Patch(m, postfix: new HarmonyMethod(lieContent));
                    }
                }
            }

            // 4. Registries
            HookRegistryMethod(harmony, robustShared, "Robust.Shared.GameObjects.EntitySystemManager", "GetEntitySystemTypes", nameof(StealthPatches.LieTypeList));
            HookRegistryMethod(harmony, robustShared, "Robust.Shared.IoC.DependencyCollection", "GetRegisteredTypes", nameof(StealthPatches.LieTypeList));
            HookRegistryGetter(harmony, robustShared, "Robust.Shared.GameObjects.ComponentFactory", "AllRegisteredTypes", nameof(StealthPatches.LieTypeList));
            HookRegistryMethod(harmony, robustShared, "Robust.Shared.Configuration.ConfigurationManager", "GetRegisteredCVars", nameof(StealthPatches.LieCvars));

            var robustClient = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Robust.Client");
            if (robustClient != null)
            {
                HookRegistryGetter(harmony, robustClient, "Robust.Client.Console.ClientConsoleHost", "AvailableCommands", nameof(StealthPatches.LieCommands));
            }

            Logger.Information("Installed Robust engine and registry stealth hooks.");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to install Robust engine stealth hooks.");
        }
    }

    public static void PatchJammer(Harmony harmony, Assembly? clientAssembly)
    {
        try
        {
            var gcType = clientAssembly?.GetType("Robust.Client.GameController")
                         ?? AccessTools.TypeByName("Robust.Client.GameController");
            var redialMethod = AccessTools.Method(gcType, "Redial");
            if (redialMethod != null)
            {
                var prefix = typeof(SentryPatcher).GetMethod(nameof(PrefixBypass), BindingFlags.Static | BindingFlags.NonPublic);
                harmony.Patch(redialMethod, prefix: new HarmonyMethod(prefix));
                Logger.Information("Installed Redial Jammer (blocks malicious server redirections).");
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to patch Redial Jammer.");
        }
    }

    private static void HookRegistryMethod(Harmony harmony, Assembly asm, string typeName, string methodName, string postfixName)
    {
        try
        {
            var t = asm.GetType(typeName);
            if (t == null) return;
            var target = t.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (target != null)
            {
                var postfix = typeof(StealthPatches).GetMethod(postfixName, BindingFlags.Public | BindingFlags.Static);
                if (postfix != null) harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            }
        }
        catch { }
    }

    private static void HookRegistryGetter(Harmony harmony, Assembly asm, string typeName, string propertyName, string postfixName)
    {
        try
        {
            var t = asm.GetType(typeName);
            if (t == null) return;
            var target = t.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)?.GetGetMethod(true);
            if (target != null)
            {
                var postfix = typeof(StealthPatches).GetMethod(postfixName, BindingFlags.Public | BindingFlags.Static);
                if (postfix != null) harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            }
        }
        catch { }
    }

    private static void PatchGeneric(Harmony harmony, MethodInfo? target, Type returnType)
    {
        if (target == null) return;
        var lieMethod = typeof(StealthPatches).GetMethod(nameof(StealthPatches.Lie))?.MakeGenericMethod(returnType);
        if (lieMethod != null)
        {
            harmony.Patch(target, postfix: new HarmonyMethod(lieMethod));
        }
    }

    private static bool PrefixBypass()
    {
        // Skip execution of target method/constructor
        return false;
    }

    private static void PrefixBroadcastRunLevel(ref object level)
    {
        if (level is not Enum || Convert.ToInt32(level) != 1) return; // ModRunLevel.Init
        if (_engineInitFired) return;
        _engineInitFired = true;

        Logger.Information("Engine reached ModRunLevel.Init. Invoking OnEngineLoaded callback.");
        try
        {
            _onEngineInitCallback?.Invoke();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Error in OnEngineLoaded lifecycle callback.");
        }
    }
}
