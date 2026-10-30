using System.Text.Json;
using System.Text.Json.Serialization;

namespace Robuster.Modding;

public class ResourcePackMeta
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
}

public class ResourcePack
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string DirectoryPath { get; set; }
    public int Priority { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string? Description { get; set; }
    public string? Author { get; set; }
    public string? Version { get; set; }
    public string? IconPath { get; set; }
}

public class ResourcePackManager
{
    private readonly List<ResourcePack> _packs = [];
    private readonly IRobusterLogger _logger = RobusterLog.ForContext<ResourcePackManager>();

    public IReadOnlyList<ResourcePack> Packs => _packs;

    public void DiscoverResourcePacks(string packsDirectory)
    {
        _packs.Clear();

        if (!Directory.Exists(packsDirectory))
        {
            Directory.CreateDirectory(packsDirectory);
            return;
        }

        var index = 0;
        foreach (var dir in Directory.GetDirectories(packsDirectory))
        {
            try
            {
                var dirName = Path.GetFileName(dir);
                var meta = ReadMeta(Path.Combine(dir, "meta.json"));

                _packs.Add(new ResourcePack
                {
                    Id = dirName.ToLowerInvariant(),
                    Name = meta?.Name ?? dirName,
                    DirectoryPath = Path.GetFullPath(dir),
                    Priority = index++,
                    Author = meta?.Author,
                    Version = meta?.Version,
                    Description = meta?.Description,
                    IconPath = File.Exists(Path.Combine(dir, "icon.png")) ? Path.Combine(dir, "icon.png") : null
                });

                _logger.Information("Discovered resource pack: {Name} ({Dir})", meta?.Name ?? dirName, dir);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed scanning resource pack directory {Dir}", dir);
            }
        }
    }

    private ResourcePackMeta? ReadMeta(string metaPath)
    {
        if (!File.Exists(metaPath)) return null;
        try
        {
            return JsonSerializer.Deserialize<ResourcePackMeta>(File.ReadAllText(metaPath));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to parse meta.json in resource pack {Path}", metaPath);
            return null;
        }
    }

    public static IEnumerable<(string CanonicalPath, string DiskPath)> EnumerateCanonicalFiles(string packDirectory)
    {
        foreach (var file in Directory.GetFiles(packDirectory, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(packDirectory, file).Replace('\\', '/');
            if (rel.Equals("meta.json", StringComparison.OrdinalIgnoreCase) ||
                rel.Equals("icon.png", StringComparison.OrdinalIgnoreCase))
                continue;

            if (rel.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
                rel = rel["Resources/".Length..];

            if (!rel.StartsWith("/"))
                rel = "/" + rel;

            yield return (rel.ToLowerInvariant(), file);
        }
    }

    public static Dictionary<string, string> BuildCanonicalFileMap(IEnumerable<ResourcePack> activePacks)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pack in activePacks.Where(p => p.IsEnabled).OrderBy(p => p.Priority))
        {
            if (!Directory.Exists(pack.DirectoryPath)) continue;
            foreach (var (canonical, disk) in EnumerateCanonicalFiles(pack.DirectoryPath))
                map[canonical] = disk;
        }

        return map;
    }
}
