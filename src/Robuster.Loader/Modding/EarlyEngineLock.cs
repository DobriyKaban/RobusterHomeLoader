using System.Reflection;
using System.Runtime.CompilerServices;

namespace Robuster.Loader.Modding;

/// <summary>
/// Robust.Client's GameController type initializer aborts the process if Harmony is already loaded.
/// This lock runs that initializer first, while HarmonyLib is still absent.
/// Harmony types are resolved only in ThenAttach, after the initializer has finished.
/// </summary>
internal static class EarlyEngineLock
{
    public static void SealController(Assembly clientAssembly)
    {
        var controller = clientAssembly.GetType("Robust.Client.GameController");
        if (controller == null)
        {
            Console.WriteLine("[LOADER] GameController type was not found on Robust.Client.");
            return;
        }

        RuntimeHelpers.RunClassConstructor(controller.TypeHandle);
        Console.WriteLine("[LOADER] GameController type initializer finished before Harmony attach.");
    }

    public static void ThenAttach(Assembly clientAssembly)
    {
        var hostType = Type.GetType("Robuster.Loader.Modding.ModHost, Robuster.Loader");
        if (hostType == null)
        {
            Console.WriteLine("[LOADER] ModHost type was not found.");
            return;
        }

        var instance = hostType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
        var preload = hostType.GetMethod("Preload", BindingFlags.Public | BindingFlags.Instance);
        if (instance == null || preload == null)
        {
            Console.WriteLine("[LOADER] ModHost.Preload was not found.");
            return;
        }

        preload.Invoke(instance, [clientAssembly]);
    }
}
