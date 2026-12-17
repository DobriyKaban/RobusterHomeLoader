namespace Robuster.Modding.Stealth;

public sealed class HideManifest
{
    public List<string> Systems { get; init; } = [];
    public List<string> Comps { get; init; } = [];
    public List<string> Ioc { get; init; } = [];
    public List<string> Cvars { get; init; } = [];
    public List<string> Commands { get; init; } = [];
    public List<string> StackNames { get; init; } = [];
    public List<string> TypePrefixes { get; init; } = [];
    public List<string> AssemblyNames { get; init; } = [];
    public List<string> EnvVars { get; init; } = [];

    public bool IsEmpty =>
        Systems.Count == 0 &&
        Comps.Count == 0 &&
        Ioc.Count == 0 &&
        Cvars.Count == 0 &&
        Commands.Count == 0 &&
        StackNames.Count == 0 &&
        TypePrefixes.Count == 0 &&
        AssemblyNames.Count == 0 &&
        EnvVars.Count == 0;

    public void MergeFrom(HideManifest? other)
    {
        if (other == null) return;
        MergeUnique(Systems, other.Systems);
        MergeUnique(Comps, other.Comps);
        MergeUnique(Ioc, other.Ioc);
        MergeUnique(Cvars, other.Cvars);
        MergeUnique(Commands, other.Commands);
        MergeUnique(StackNames, other.StackNames);
        MergeUnique(TypePrefixes, other.TypePrefixes);
        MergeUnique(AssemblyNames, other.AssemblyNames);
        MergeUnique(EnvVars, other.EnvVars);
    }

    private static void MergeUnique(List<string> destination, IEnumerable<string> source)
    {
        foreach (var entry in source)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            var trimmed = entry.Trim();
            if (!destination.Contains(trimmed, StringComparer.Ordinal))
                destination.Add(trimmed);
        }
    }
}
