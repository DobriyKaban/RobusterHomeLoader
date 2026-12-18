using System.Reflection;
using HarmonyLib;
using Robuster.Modding.Injection;
using Robuster.Modding.Stealth;

namespace Robuster.Loader.Modding;

internal static class ModuleInjector
{
    private static int _sharedAttached;
    private static int _clientAttached;
    private static Harmony? _harmony;

    public static void Attach(Harmony harmony)
    {
        _harmony = harmony;
        AppDomain.CurrentDomain.AssemblyLoad += (_, args) => TryAttach(args.LoadedAssembly);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            TryAttach(assembly);
    }

    private static void TryAttach(Assembly assembly)
    {
        if (_harmony == null) return;
        var name = assembly.GetName().Name;

        if (string.Equals(name, "Robust.Client", StringComparison.Ordinal))
        {
            if (Interlocked.Exchange(ref _clientAttached, 1) == 0)
                SentryPatcher.PatchClientStealth(_harmony, assembly);
            return;
        }

        if (!string.Equals(name, "Robust.Shared", StringComparison.Ordinal))
            return;

        if (Interlocked.Exchange(ref _sharedAttached, 1) != 0)
            return;

        SentryPatcher.PatchModLoader(_harmony, () => ModHost.Instance.OnEngineLoaded());
        SentryPatcher.PatchEngineStealth(_harmony, assembly);

        var loaderType = assembly.GetType("Robust.Shared.ContentPack.ModLoader");
        if (loaderType == null)
        {
            Console.WriteLine("[LOADER] Robust.Shared.ContentPack.ModLoader was not found.");
            return;
        }

        var hooked = 0;
        foreach (var method in ContentPackGate.FindModuleEntryMethods(loaderType))
        {
            try
            {
                var postfix = method.ReturnType == typeof(bool)
                    ? new HarmonyMethod(typeof(ModuleInjector), nameof(AfterModulesWithResult))
                    : new HarmonyMethod(typeof(ModuleInjector), nameof(AfterModules));
                _harmony.Patch(method, postfix: postfix);
                hooked++;
                Console.WriteLine("[LOADER] Hooked " + loaderType.FullName + "." + method.Name);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LOADER] Could not hook " + method.Name + ": " + ex.Message);
            }
        }

        if (hooked == 0)
            Console.WriteLine("[LOADER] No ModLoader entry points were hooked.");
    }

    public static void AfterModulesWithResult(object __instance, bool __result) =>
        ContentModuleBinder.Bind(__instance, __result);

    public static void AfterModules(object __instance) =>
        ContentModuleBinder.Bind(__instance, true);
}
