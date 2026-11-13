using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Robuster.Modding.Analysis;

/// <summary>
/// Orders patch DLLs so referenced companion assemblies from the same set are loaded first.
/// </summary>
public static class AssemblyLoadOrder
{
    public static IReadOnlyList<string> Sort(IEnumerable<string> dllPaths)
    {
        var files = dllPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToList();

        var byAssemblyName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var references = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            try
            {
                var (assemblyName, deps) = ReadReferences(file);
                byAssemblyName.TryAdd(assemblyName, file);
                references[file] = deps;
            }
            catch
            {
                references[file] = [];
            }
        }

        var ordered = new List<string>(files.Count);
        var visitState = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
            Walk(file);

        return ordered;

        void Walk(string file)
        {
            if (visitState.TryGetValue(file, out var state) && state != 0)
                return;

            visitState[file] = 1;
            if (references.TryGetValue(file, out var deps))
            {
                foreach (var dep in deps)
                {
                    if (byAssemblyName.TryGetValue(dep, out var depPath) &&
                        !file.Equals(depPath, StringComparison.OrdinalIgnoreCase))
                    {
                        Walk(depPath);
                    }
                }
            }

            visitState[file] = 2;
            ordered.Add(file);
        }
    }

    public static (string AssemblyName, List<string> References) ReadReferences(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream, PEStreamOptions.PrefetchMetadata);
        var reader = pe.GetMetadataReader();
        var assemblyName = reader.GetString(reader.GetAssemblyDefinition().Name);
        var deps = new List<string>();
        foreach (var handle in reader.AssemblyReferences)
            deps.Add(reader.GetString(reader.GetAssemblyReference(handle).Name));
        return (assemblyName, deps);
    }
}
