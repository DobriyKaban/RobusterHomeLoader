using System.Reflection;
using HarmonyLib;
using Robuster.Modding.Injection;

namespace Robuster.Loader.Modding;

/// <summary>
/// Binds postfix hooks onto Robust module load methods once Robust.Shared is in the process.
/// Uses AccessTools instead of compile-time patch attributes so attach can wait for the engine.
/// </summary>
internal static class ModuleInjector
{
    private static int _attached;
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
        if (assembly.GetName().Name != "Robust.Shared")
            return;
        if (Interlocked.Exchange(ref _attached, 1) != 0)
            return;
        if (_harmony == null)
            return;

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
