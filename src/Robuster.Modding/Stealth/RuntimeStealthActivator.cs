using System.Reflection;
using HarmonyLib;

namespace Robuster.Modding.Stealth;

public static class RuntimeStealthActivator
{
    private static Harmony? _runtimeHarmony;

    public static void ActivateForInjectedAssembly(Assembly? payloadAssembly)
    {
        StealthManager.RegisterInfrastructureAssemblies();
        if (payloadAssembly != null)
        {
            StealthManager.RegisterHiddenAssembly(payloadAssembly);
            SeditionBridge.Bind(payloadAssembly);
        }

        var harmony = _runtimeHarmony ??= new Harmony("robuster.runtime.stealth");
        SentryPatcher.PatchStealth(harmony);

        var shared = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Robust.Shared", StringComparison.Ordinal));
        if (shared != null)
            SentryPatcher.PatchEngineStealth(harmony, shared);

        var client = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Robust.Client", StringComparison.Ordinal));
        if (client != null)
            SentryPatcher.PatchClientStealth(harmony, client);
    }
}

