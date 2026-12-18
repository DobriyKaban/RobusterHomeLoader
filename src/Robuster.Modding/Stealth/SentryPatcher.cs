using System.Reflection;
using System.Runtime.Loader;
using HarmonyLib;

namespace Robuster.Modding.Stealth;

public static class SentryPatcher
{
    private static readonly IRobusterLogger Logger = RobusterLog.ForContext(nameof(SentryPatcher));
    private static Action? _onEngineInitCallback;
    private static int _engineInitFired;
    private static int _modLoaderPatched;
    private static int _coreStealthPatched;
    private static int _engineStealthPatched;
    private static int _clientStealthPatched;

    public static void PatchGameControllerEarly(Harmony harmony, Assembly? clientAssembly)
    {
        try
        {
            var gcType = clientAssembly?.GetType("Robust.Client.GameController")
                         ?? AccessTools.TypeByName("Robust.Client.GameController");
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
            if (prefix == null) return;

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
        if (Volatile.Read(ref _modLoaderPatched) != 0)
            return;

        try
        {
            var shared = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Robust.Shared", StringComparison.Ordinal));
            var epType = shared?.GetType("Robust.Shared.ContentPack.BaseModLoader")
                         ?? AccessTools.TypeByName("Robust.Shared.ContentPack.BaseModLoader");
            var method = AccessTools.Method(epType, "BroadcastRunLevel");
            if (method == null)
                return;

            if (Interlocked.Exchange(ref _modLoaderPatched, 1) != 0)
                return;

            var prefix = typeof(SentryPatcher).GetMethod(nameof(PrefixBroadcastRunLevel), BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(method, prefix: new HarmonyMethod(prefix));
            Logger.Information("Installed BaseModLoader.BroadcastRunLevel lifecycle hook.");
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _modLoaderPatched, 0);
            Logger.Error(ex, "Failed to install BaseModLoader.BroadcastRunLevel hook.");
        }
    }

    public static void PatchStealth(Harmony harmony)
    {
        if (Interlocked.Exchange(ref _coreStealthPatched, 1) != 0)
            return;

        try
        {
            using var _ = StealthManager.ForceHiddenCallerView();
            var runtimeAsmType = typeof(SentryPatcher).Assembly.GetType();
            var runtimeTypeType = typeof(object).GetType();

            PatchGeneric(harmony, typeof(AppDomain).GetMethod(nameof(AppDomain.GetAssemblies), Type.EmptyTypes), typeof(Assembly[]));
            PatchGeneric(harmony, runtimeAsmType.GetMethod(nameof(Assembly.GetReferencedAssemblies), Type.EmptyTypes), typeof(AssemblyName[]));
            PatchGeneric(harmony, typeof(AssemblyLoadContext).GetProperty(nameof(AssemblyLoadContext.Assemblies))?.GetGetMethod(), typeof(IEnumerable<Assembly>));
            PatchGeneric(harmony, typeof(AssemblyLoadContext).GetProperty(nameof(AssemblyLoadContext.All))?.GetGetMethod(), typeof(IEnumerable<AssemblyLoadContext>));
            PatchGeneric(harmony, typeof(Assembly).GetMethod(nameof(Assembly.GetTypes), Type.EmptyTypes), typeof(Type[]));

            var runtimeGetTypes = runtimeAsmType.GetMethod(nameof(Assembly.GetTypes), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (runtimeGetTypes != null && !runtimeGetTypes.IsAbstract)
                PatchGeneric(harmony, runtimeGetTypes, typeof(Type[]));

            PatchGetterTargets(harmony, typeof(Assembly), runtimeAsmType, nameof(Assembly.DefinedTypes), nameof(StealthPatches.LieDefinedTypes));
            PatchGetterTargets(harmony, typeof(Assembly), runtimeAsmType, nameof(Assembly.Location), nameof(StealthPatches.LieLocation));
            PatchGetterTargets(harmony, typeof(Type), runtimeTypeType, nameof(Type.Assembly), nameof(StealthPatches.LieTypeAssembly));

            var lieGetType = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieGetType), BindingFlags.Public | BindingFlags.Static);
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
                        harmony.Patch(target, postfix: new HarmonyMethod(lieGetType));
                }
            }

            var lieStack = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieStackTrace), BindingFlags.Public | BindingFlags.Static);
            var envStack = typeof(Environment).GetProperty(nameof(Environment.StackTrace))?.GetGetMethod();
            if (envStack != null && lieStack != null)
                harmony.Patch(envStack, postfix: new HarmonyMethod(lieStack));

            var lieExStack = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieExceptionStackTrace), BindingFlags.Public | BindingFlags.Static);
            var exStack = typeof(Exception).GetProperty(nameof(Exception.StackTrace))?.GetGetMethod();
            if (exStack != null && lieExStack != null)
                harmony.Patch(exStack, postfix: new HarmonyMethod(lieExStack));

            var lieEnv = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieEnvironmentVariable), BindingFlags.Public | BindingFlags.Static);
            if (lieEnv != null)
            {
                var getEnv1 = typeof(Environment).GetMethod(nameof(Environment.GetEnvironmentVariable), [typeof(string)]);
                var getEnv2 = typeof(Environment).GetMethod(nameof(Environment.GetEnvironmentVariable), [typeof(string), typeof(EnvironmentVariableTarget)]);
                if (getEnv1 != null) harmony.Patch(getEnv1, postfix: new HarmonyMethod(lieEnv));
                if (getEnv2 != null) harmony.Patch(getEnv2, postfix: new HarmonyMethod(lieEnv));
            }

            AssemblyLoadSilencer.SilenceExistingWatchers(harmony);
            Logger.Information("Installed core Stealth reflection, stack, and env filters.");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to apply core Stealth reflection patches.");
        }
    }

    public static void PatchEngineStealth(Harmony harmony, Assembly? robustShared)
    {
        if (Interlocked.Exchange(ref _engineStealthPatched, 1) != 0)
            return;

        robustShared ??= AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Robust.Shared");

        if (robustShared == null)
        {
            Interlocked.Exchange(ref _engineStealthPatched, 0);
            Logger.Warning("Robust.Shared not loaded; skipping engine stealth patches.");
            return;
        }

        try
        {
            using var _ = StealthManager.ForceHiddenCallerView();
            var refManType = robustShared.GetType("Robust.Shared.Reflection.ReflectionManager");
            if (refManType != null)
            {
                HookRegistryGetter(harmony, refManType, "Assemblies", nameof(StealthPatches.LieReflection));
                HookRegistryMethod(harmony, refManType, "FindAllTypes", Type.EmptyTypes, nameof(StealthPatches.LieFindAllTypes));

                var lieLoose = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieTryLooseGetType), BindingFlags.Public | BindingFlags.Static);
                if (lieLoose != null)
                {
                    foreach (var m in refManType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (m.Name == "TryLooseGetType" && m.ReturnType == typeof(bool))
                            harmony.Patch(m, postfix: new HarmonyMethod(lieLoose));
                    }
                }
            }

            var baseModLoader = robustShared.GetType("Robust.Shared.ContentPack.BaseModLoader");
            if (baseModLoader != null)
                HookRegistryGetter(harmony, baseModLoader, "LoadedModules", nameof(StealthPatches.LieModLoader));

            var resMan = robustShared.GetType("Robust.Shared.ContentPack.ResourceManager");
            if (resMan != null)
            {
                var lieContent = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieContentFindFiles), BindingFlags.Public | BindingFlags.Static);
                if (lieContent != null)
                {
                    foreach (var m in resMan.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic)
                        .Where(m => m.Name == "ContentFindFiles" && m.DeclaringType == resMan))
                    {
                        harmony.Patch(m, postfix: new HarmonyMethod(lieContent));
                    }
                }
            }

            HookRegistryMethod(harmony, robustShared, "Robust.Shared.GameObjects.EntitySystemManager", "GetEntitySystemTypes", nameof(StealthPatches.LieTypeList));
            HookRegistryMethod(harmony, robustShared, "Robust.Shared.IoC.DependencyCollection", "GetRegisteredTypes", nameof(StealthPatches.LieTypeList));
            HookRegistryGetter(harmony, robustShared, "Robust.Shared.GameObjects.ComponentFactory", "AllRegisteredTypes", nameof(StealthPatches.LieTypeList));
            HookRegistryMethod(harmony, robustShared, "Robust.Shared.Configuration.ConfigurationManager", "GetRegisteredCVars", nameof(StealthPatches.LieCvars));
            HookRegisterCVarCapture(harmony, robustShared);
            HookEntityComponents(harmony, robustShared);

            AssemblyLoadSilencer.SilenceExistingWatchers(harmony);
            Logger.Information("Installed Robust engine and registry stealth hooks.");
            PatchClientStealth(harmony, null);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to install Robust engine stealth hooks.");
        }
    }

    public static void PatchClientStealth(Harmony harmony, Assembly? robustClient)
    {
        robustClient ??= AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Robust.Client", StringComparison.Ordinal));
        if (robustClient == null) return;
        if (Interlocked.Exchange(ref _clientStealthPatched, 1) != 0) return;

        try
        {
            using var _ = StealthManager.ForceHiddenCallerView();
            HookRegistryGetter(harmony, robustClient, "Robust.Client.Console.ClientConsoleHost", "AvailableCommands", nameof(StealthPatches.LieCommands));
            HookUiChildrenEnumerator(harmony, robustClient);
            AssemblyLoadSilencer.SilenceExistingWatchers(harmony);
            Logger.Information("Installed Robust.Client UI and console stealth hooks.");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to install Robust.Client stealth hooks.");
        }
    }

    private static void HookRegisterCVarCapture(Harmony harmony, Assembly robustShared)
    {
        try
        {
            var cfgType = robustShared.GetType("Robust.Shared.Configuration.ConfigurationManager");
            var registerMethod = cfgType?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m => m.Name == "RegisterCVar" &&
                                     !m.IsGenericMethod &&
                                     m.GetParameters() is { Length: >= 2 } parameters &&
                                     parameters[0].ParameterType == typeof(string));
            var capturePrefix = typeof(StealthPatches).GetMethod(nameof(StealthPatches.CaptureRegisteredCVar), BindingFlags.Public | BindingFlags.Static);
            if (registerMethod != null && capturePrefix != null)
                harmony.Patch(registerMethod, prefix: new HarmonyMethod(capturePrefix));
        }
        catch
        {
        }
    }

    private static void HookEntityComponents(Harmony harmony, Assembly robustShared)
    {
        try
        {
            var entMgr = robustShared.GetType("Robust.Shared.GameObjects.EntityManager");
            var target = entMgr?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m => m.Name == "GetComponents" &&
                                     m.GetParameters().Length == 1 &&
                                     m.ReturnType.IsGenericType);
            if (target == null) return;

            var elemType = target.ReturnType.GetGenericArguments()[0];
            var postfix = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieComponents), BindingFlags.Public | BindingFlags.Static)
                ?.MakeGenericMethod(elemType);
            if (postfix != null)
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        }
        catch
        {
        }
    }

    private static void HookUiChildrenEnumerator(Harmony harmony, Assembly robustClient)
    {
        try
        {
            var enumType = robustClient.GetType("Robust.Client.UserInterface.Control+OrderedChildCollection+Enumerator");
            var moveNext = enumType?.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            var genericPostfix = typeof(StealthPatches).GetMethod(nameof(StealthPatches.LieUiChildMoveNext), BindingFlags.Public | BindingFlags.Static);
            if (enumType != null && moveNext != null && genericPostfix != null)
                harmony.Patch(moveNext, postfix: new HarmonyMethod(genericPostfix.MakeGenericMethod(enumType)));
        }
        catch
        {
        }
    }

    public static void PatchJammer(Harmony harmony, Assembly? clientAssembly)
    {
        try
        {
            var gcType = clientAssembly?.GetType("Robust.Client.GameController")
                         ?? AccessTools.TypeByName("Robust.Client.GameController");
            var redialMethod = AccessTools.Method(gcType, "Redial");
            if (redialMethod == null) return;

            var prefix = typeof(SentryPatcher).GetMethod(nameof(PrefixBypass), BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(redialMethod, prefix: new HarmonyMethod(prefix));
            Logger.Information("Installed Redial Jammer (blocks malicious server redirections).");
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to patch Redial Jammer.");
        }
    }

    private static void PatchGetterTargets(Harmony harmony, Type baseType, Type runtimeType, string propertyName, string postfixName)
    {
        var postfix = typeof(StealthPatches).GetMethod(postfixName, BindingFlags.Public | BindingFlags.Static);
        if (postfix == null) return;

        var targets = new List<MethodInfo>();
        var baseGetter = baseType.GetProperty(propertyName)?.GetGetMethod();
        if (baseGetter != null && !baseGetter.IsAbstract)
            targets.Add(baseGetter);

        var runtimeGetter = runtimeType.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)?.GetGetMethod()
                            ?? runtimeType.GetProperty(propertyName)?.GetGetMethod();
        if (runtimeGetter != null && !runtimeGetter.IsAbstract && !targets.Contains(runtimeGetter))
            targets.Add(runtimeGetter);

        foreach (var target in targets)
        {
            try
            {
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            }
            catch (Exception ex)
            {
                Logger.Warning("Hook {Type}.{Prop} failed: {Message}", target.DeclaringType?.Name ?? "?", propertyName, ex.Message);
            }
        }
    }

    private static void HookRegistryMethod(Harmony harmony, Assembly asm, string typeName, string methodName, string postfixName)
    {
        var t = asm.GetType(typeName);
        if (t != null)
            HookRegistryMethod(harmony, t, methodName, Type.EmptyTypes, postfixName);
    }

    private static void HookRegistryMethod(Harmony harmony, Type t, string methodName, Type[] sig, string postfixName)
    {
        try
        {
            var target = t.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, sig, null);
            if (target == null) return;

            var postfix = typeof(StealthPatches).GetMethod(postfixName, BindingFlags.Public | BindingFlags.Static);
            if (postfix != null)
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        }
        catch
        {
        }
    }

    private static void HookRegistryGetter(Harmony harmony, Assembly asm, string typeName, string propertyName, string postfixName)
    {
        var t = asm.GetType(typeName);
        if (t != null)
            HookRegistryGetter(harmony, t, propertyName, postfixName);
    }

    private static void HookRegistryGetter(Harmony harmony, Type t, string propertyName, string postfixName)
    {
        try
        {
            var target = t.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)?.GetGetMethod(true);
            if (target == null) return;

            var postfix = typeof(StealthPatches).GetMethod(postfixName, BindingFlags.Public | BindingFlags.Static);
            if (postfix != null)
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        }
        catch
        {
        }
    }

    private static void PatchGeneric(Harmony harmony, MethodInfo? target, Type returnType)
    {
        if (target == null || target.IsAbstract) return;
        var lieMethod = typeof(StealthPatches).GetMethod(nameof(StealthPatches.Lie), BindingFlags.Public | BindingFlags.Static)?.MakeGenericMethod(returnType);
        if (lieMethod != null)
            harmony.Patch(target, postfix: new HarmonyMethod(lieMethod));
    }

    private static bool PrefixBypass() => false;

    private static void PrefixBroadcastRunLevel(ref object level)
    {
        if (level is not Enum || Convert.ToInt32(level) != 1) return;
        if (Interlocked.Exchange(ref _engineInitFired, 1) != 0) return;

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
