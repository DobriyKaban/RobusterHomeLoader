using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Robuster.Modding.Analysis;
using Robuster.Modding.Injection;
using Robuster.Modding.Stealth;

namespace Robuster.Loader.Modding;

internal static class ContentModuleBinder
{
    private static readonly HashSet<Assembly> InitializedEntries = [];
    private static int _bound;
    private static IReadOnlyList<string> _payloads = [];
    private static bool _resolverHooked;

    public static void Prepare(IReadOnlyList<string> payloadPaths)
    {
        _bound = 0;
        _payloads = AssemblyLoadOrder.Sort(payloadPaths.Where(File.Exists).Select(Path.GetFullPath));
        var searchDirs = CompanionAssemblies.SearchDirectories(_payloads);
        ContentPackGate.SetSearchDirectories(searchDirs);
        StealthManager.EnableAutoCloakForDirectories(searchDirs);

        using var _ = AssemblyLoadSilencer.Suppress();
        HookDefaultContext();
        WarmSidecars();

        Console.WriteLine($"[LOADER] Armed payloads queued: {_payloads.Count}");
        foreach (var path in _payloads)
            Console.WriteLine("[LOADER]   " + path);
        foreach (var sidecar in CompanionAssemblies.SidecarPaths(_payloads))
            Console.WriteLine("[LOADER]   sidecar " + sidecar);
    }

    public static void Bind(object modLoader, bool gameModulesOk)
    {
        if (!gameModulesOk)
        {
            Console.WriteLine("[LOADER] Game modules failed; skipping patch side-load.");
            return;
        }

        if (_payloads.Count == 0)
        {
            if (Interlocked.Exchange(ref _bound, 1) == 0)
                Console.WriteLine("[LOADER] No armed patch DLLs in launch manifest.");
            return;
        }

        if (!HasContentAssemblies())
            return;

        if (Interlocked.Exchange(ref _bound, 1) != 0)
            return;

        using var scope = AssemblyLoadSilencer.Suppress(global: true);

        try
        {
            ContentPackGate.WireAssemblyLookups(modLoader);
        }
        catch (Exception ex)
        {
            Console.WriteLine("[LOADER] Could not attach content-pack lookups: " + FirstLine(ex.Message));
        }

        foreach (var path in _payloads)
        {
            var name = Path.GetFileName(path);
            try
            {
                var preloadedAsm = Assembly.LoadFrom(path);
                StealthManager.RegisterHiddenAssembly(preloadedAsm);
                SeditionBridge.Bind(preloadedAsm);

                var targetAsm = preloadedAsm;
                bool initialized;
                using (StealthManager.ForceHiddenCallerView())
                {
                    initialized = ContentPackGate.TryInitLoadedAssembly(modLoader, preloadedAsm);
                    if (!initialized)
                    {
                        initialized = ContentPackGate.TryFeedDiskAssembly(modLoader, path);
                        if (initialized)
                        {
                            targetAsm = TryFindLoadedModuleAssembly(modLoader, preloadedAsm) ?? preloadedAsm;
                            if (!ReferenceEquals(targetAsm, preloadedAsm))
                            {
                                StealthManager.RegisterHiddenAssembly(targetAsm);
                                SeditionBridge.Bind(targetAsm);
                            }
                        }
                    }
                }

                if (!initialized)
                {
                    Console.WriteLine("[LOADER] ModLoader entry point was not found for " + name);
                    continue;
                }

                var entryInvoked = false;
                var shouldInvoke = InitializedEntries.Add(preloadedAsm);
                if (!ReferenceEquals(targetAsm, preloadedAsm))
                {
                    shouldInvoke &= InitializedEntries.Add(targetAsm);
                }

                if (shouldInvoke)
                {
                    using var _ = StealthManager.ForceHiddenCallerView();
                    entryInvoked = SeditionBridge.TryInvokeSubverterEntry(targetAsm);
                    if (!entryInvoked && !ReferenceEquals(targetAsm, preloadedAsm))
                    {
                        entryInvoked = SeditionBridge.TryInvokeSubverterEntry(preloadedAsm);
                    }
                }

                Console.WriteLine($"[LOADER] Side-loaded {name} (entry={entryInvoked})");
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException { InnerException: { } cause } ? cause : ex;
                Console.WriteLine($"[LOADER] Failed {name}: {inner.GetType().Name}: {FirstLine(inner.Message)}");
            }
        }

        var uninlined = CallSiteUninliner.EnsureCallersUninlined(ModHost.Instance.Harmony);
        if (uninlined > 0)
            Console.WriteLine($"[LOADER] Un-inlined {uninlined} Tier-1 JIT call site(s).");
    }

    private static bool HasContentAssemblies()
    {
        var hasClient = false;
        var hasShared = false;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var n = asm.GetName().Name;
            if (string.Equals(n, "Content.Client", StringComparison.Ordinal))
                hasClient = true;
            else if (string.Equals(n, "Content.Shared", StringComparison.Ordinal))
                hasShared = true;
            if (hasClient && hasShared)
                return true;
        }
        return hasClient;
    }

    private static Assembly? TryFindLoadedModuleAssembly(object modLoader, Assembly candidate)
    {
        try
        {
            var candidateName = candidate.GetName().Name;
            if (string.IsNullOrEmpty(candidateName)) return null;

            var prop = modLoader.GetType().GetProperty("LoadedModules", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (prop?.GetValue(modLoader) is not System.Collections.IEnumerable modules) return null;

            Assembly? fallback = null;
            foreach (var mod in modules)
            {
                if (mod == null) continue;
                var asmProp = mod.GetType().GetProperty("GameAssembly", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (asmProp?.GetValue(mod) is not Assembly loadedAsm) continue;
                if (ReferenceEquals(loadedAsm, candidate)) return loadedAsm;
                if (string.Equals(loadedAsm.GetName().Name, candidateName, StringComparison.OrdinalIgnoreCase))
                {
                    fallback = loadedAsm;
                }
            }

            return fallback;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<string> PathsFromManifest(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("mods", out var mods))
            return [];

        var paths = new List<string>();
        foreach (var entry in mods.EnumerateArray())
        {
            var value = entry.GetString();
            if (!string.IsNullOrWhiteSpace(value) && File.Exists(value))
                paths.Add(Path.GetFullPath(value));
        }

        return paths;
    }

    internal static void ResetBindingGuard() => _bound = 0;

    private static void WarmSidecars()
    {
        foreach (var sidecar in CompanionAssemblies.SidecarPaths(_payloads))
        {
            try
            {
                var asm = Assembly.LoadFrom(sidecar);
                StealthManager.RegisterHiddenAssembly(asm);
                SeditionBridge.Bind(asm);
                Console.WriteLine("[LOADER] Warmed sidecar " + Path.GetFileName(sidecar));
            }
            catch (Exception ex)
            {
                Console.WriteLine("[LOADER] Sidecar warm failed " + Path.GetFileName(sidecar) + ": " + FirstLine(ex.Message));
            }
        }
    }

    private static void HookDefaultContext()
    {
        if (_resolverHooked) return;
        _resolverHooked = true;
        AssemblyLoadContext.Default.Resolving += (_, name) => ContentPackGate.ResolveFromArmedFolders(name);
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            ContentPackGate.ResolveFromArmedFolders(new AssemblyName(args.Name));
    }

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var breakAt = text.IndexOf('\n');
        return (breakAt < 0 ? text : text[..breakAt]).Trim();
    }
}
