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
        foreach (var directory in searchDirectories)
        {
            var candidate = Path.Combine(directory, name);
            if (!File.Exists(candidate)) continue;
            return File.OpenRead(candidate);
        }

        return null;
    }

    public static bool IsEngineOrFramework(string? assemblyName)
    {
        if (string.IsNullOrWhiteSpace(assemblyName)) return true;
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
