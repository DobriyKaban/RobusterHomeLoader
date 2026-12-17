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
        ContentPackGate.SetSearchDirectories(CompanionAssemblies.SearchDirectories(_payloads));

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
        if (Interlocked.Exchange(ref _bound, 1) != 0)
            return;

        if (!gameModulesOk)
        {
            Console.WriteLine("[LOADER] Game modules failed; skipping patch side-load.");
            return;
        }

        if (_payloads.Count == 0)
        {
            Console.WriteLine("[LOADER] No armed patch DLLs in launch manifest.");
            return;
        }

        using var scope = AssemblyLoadSilencer.Suppress(global: true);

        void OnDuringBindLoad(object? _, AssemblyLoadEventArgs args)
        {
            StealthManager.RegisterHiddenAssembly(args.LoadedAssembly);
            SeditionBridge.Bind(args.LoadedAssembly);
        }

        AppDomain.CurrentDomain.AssemblyLoad += OnDuringBindLoad;
        try
        {
            ContentPackGate.WireAssemblyLookups(modLoader);
        }
        catch (Exception ex)
        {
            Console.WriteLine("[LOADER] Could not attach content-pack lookups: " + FirstLine(ex.Message));
        }

        try
        {
            foreach (var path in _payloads)
            {
                var name = Path.GetFileName(path);
                try
                {
                    var preloadedAsm = Assembly.LoadFrom(path);
                    StealthManager.RegisterHiddenAssembly(preloadedAsm);
                    SeditionBridge.Bind(preloadedAsm);

                    if (!ContentPackGate.TryFeedDiskAssembly(modLoader, path))
                    {
                        Console.WriteLine("[LOADER] ModLoader.LoadGameAssembly was not found for " + name);
                        continue;
                    }

                    if (InitializedEntries.Add(preloadedAsm))
                        SeditionBridge.TryInvokeSubverterEntry(preloadedAsm);

                    Console.WriteLine("[LOADER] Side-loaded " + name);
                }
                catch (Exception ex)
                {
                    var inner = ex is TargetInvocationException { InnerException: { } cause } ? cause : ex;
                    Console.WriteLine($"[LOADER] Failed {name}: {inner.GetType().Name}: {FirstLine(inner.Message)}");
                }
            }
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnDuringBindLoad;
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
