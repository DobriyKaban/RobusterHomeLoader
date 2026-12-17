using System.Reflection;

namespace Robuster.Modding.Analysis;

/// <summary>
/// Finds helper DLLs that sit next to an armed patch and are referenced by it.
/// Those files are not patches themselves, so the catalog never lists them,
/// but the patch will not boot inside Robust's content load context without them.
/// </summary>
public static class CompanionAssemblies
{
    public static IReadOnlyList<string> SearchDirectories(IEnumerable<string> armedPatches)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return armedPatches
            .Where(File.Exists)
            .Select(path => Path.GetDirectoryName(Path.GetFullPath(path)))
            .Where(dir => !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            .Distinct(comparer)
            .ToArray()!;
    }

    public static IReadOnlyList<string> SidecarPaths(IEnumerable<string> armedPatches)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var pending = new Queue<string>();
        var seen = new HashSet<string>(comparer);
        var sidecars = new List<string>();

        foreach (var patch in armedPatches)
        {
            if (string.IsNullOrWhiteSpace(patch) || !File.Exists(patch)) continue;
            var full = Path.GetFullPath(patch);
            if (!seen.Add(full)) continue;
            pending.Enqueue(full);
        }

        var patchRoots = new HashSet<string>(seen, comparer);

        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            string[] references;
            try
            {
                references = AssemblyLoadOrder.ReadReferences(current).References.ToArray();
            }
            catch
            {
                continue;
            }

            var directory = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(directory)) continue;

            foreach (var reference in references)
            {
                if (IsEngineOrFramework(reference)) continue;
                var candidate = Path.Combine(directory, reference + ".dll");
                if (!File.Exists(candidate)) continue;
                var full = Path.GetFullPath(candidate);
                if (!seen.Add(full)) continue;
                if (!patchRoots.Contains(full))
                    sidecars.Add(full);
                pending.Enqueue(full);
            }
        }

        return AssemblyLoadOrder.Sort(sidecars);
    }

    public static Assembly? Resolve(AssemblyName name, IReadOnlyList<string> searchDirectories)
    {
        if (string.IsNullOrEmpty(name.Name)) return null;

        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (string.Equals(loaded.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase))
                return loaded;
        }

        // A probe for an assembly the game itself ships must never be answered from the mods folder.
        // The DLL next to a patch is the modder's build-time copy of some engine or content release,
        // which is always older than the station's, and handing it over silently swaps the types the
        // patch was compiled against. Filtering here covers the runtime probes; SidecarPaths covers
        // the eager warm-up that happens before the engine has loaded anything.
        if (IsEngineOrFramework(name.Name)) return null;

        foreach (var directory in searchDirectories)
        {
            var candidate = Path.Combine(directory, name.Name + ".dll");
            if (!File.Exists(candidate)) continue;
            try
            {
                return Assembly.LoadFrom(candidate);
            }
            catch
            {
                // Keep probing other folders.
            }
        }

        return null;
    }

    public static Stream? Open(string fileName, IReadOnlyList<string> searchDirectories)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var name = Path.GetFileName(fileName);

        // Same rule as Resolve, applied to the stream hook the content verifier uses: the server's
        // own assemblies are never allowed to come out of the mods folder, so a dropped-in copy
        // cannot replace the build the station is running.
        if (IsEngineOrFramework(Path.GetFileNameWithoutExtension(name))) return null;

        foreach (var directory in searchDirectories)
        {
            var candidate = Path.Combine(directory, name);
            if (!File.Exists(candidate)) continue;
            return File.OpenRead(candidate);
        }

        return null;
    }

    /// <summary>
    /// The assemblies that the game supplies itself, by exact identity. A mod folder commonly
    /// contains the modder's copies of these (they sit next to <c>Robust.Shared.dll</c> in the
    /// reference set), and loading one of those copies into the default context puts a second,
    /// stale version of the same simple name next to the real one. Reflection walks that
    /// duplicate and resolves types against the wrong metadata: measured on 2026-12-17, a
    /// <c>mods\Content.Shared.dll</c> from December 2025 made <c>Assembly.GetType</c> throw
    /// <c>MissingMethodException: IComponentDelta.Instantiate()</c> against the station's engine
    /// 297.0.2, and because the probe ran inside an entity system's <c>Initialize()</c> the whole
    /// client startup died with it — the station answered the handshake, the client received three
    /// full game states, applied none of them (<c>Tick: 0/0/0</c>, <c>Applicable states: 0</c>) and
    /// sat on "Подключен" until the server kicked it.
    /// </summary>
    private static readonly string[] GameAssemblyNames =
    [
        "Content.Shared",
        "Content.Shared.Database",
        "Content.Client",
        "Content.Server",
        "Content.Packaged",
        "Content.Benchmarks",
        "Content.IntegrationTests",
        "Robust.LoaderApi",
        "SS14.Launcher",
        "SS14.Wizard"
    ];

    public static bool IsEngineOrFramework(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName)) return true;
        if (Array.IndexOf(GameAssemblyNames, assemblyName) >= 0) return true;
        if (assemblyName.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) ||
            assemblyName.Equals("netstandard", StringComparison.OrdinalIgnoreCase) ||
            assemblyName.Equals("System", StringComparison.OrdinalIgnoreCase) ||
            assemblyName.Equals("WindowsBase", StringComparison.OrdinalIgnoreCase))
            return true;

        return assemblyName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("Robust.", StringComparison.OrdinalIgnoreCase) ||
               assemblyName.StartsWith("SpaceWizards.", StringComparison.OrdinalIgnoreCase);
    }
}
