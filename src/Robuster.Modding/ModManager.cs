namespace Robuster.Modding;

public class ModManager
{
    private readonly object _sync = new();
    private readonly List<IRobusterMod> _mods = [];
    private readonly List<ModDiscoveryIssue> _issues = [];
    private readonly ModMetadataReader _metadata = new();
    private readonly IRobusterLogger _logger;
    private string? _lastFingerprint;

    public IReadOnlyList<IRobusterMod> Mods => _mods;
    public IReadOnlyList<ModDiscoveryIssue> Issues => _issues;
    public int ScannedAssemblies { get; private set; }

    public ModManager(IRobusterLogger? logger = null) => _logger = logger ?? RobusterLog.ForContext<ModManager>();

    public void DiscoverMods(string modsDirectory) => DiscoverMods([modsDirectory]);

    public void DiscoverMods(IEnumerable<string> modsDirectories)
    {
        lock (_sync)
        {
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var directories = modsDirectories.Distinct(comparer).Order(comparer).ToArray();
            var scanIssues = new List<ModDiscoveryIssue>();
            var files = CollectModFiles(directories, comparer, scanIssues);

            var fingerprint = Fingerprint(directories, files);
            if (fingerprint == _lastFingerprint)
            {
                ScannedAssemblies = files.Count;
                return;
            }
            _lastFingerprint = fingerprint;

            _mods.Clear();
            _issues.Clear();
            _issues.AddRange(scanIssues);
            ScannedAssemblies = 0;

            foreach (var path in files)
            {
                ScannedAssemblies++;
                try
                {
                    foreach (var descriptor in _metadata.Read(path))
                    {
                        _mods.Add(new CatalogMod(descriptor));
                        _logger.Information($"Discovered {descriptor.Format} mod '{descriptor.Name}' in {path}");
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or BadImageFormatException or ArgumentException or InvalidOperationException)
                {
                    ReportIssue(path, ex.Message);
                }
            }
        }
    }

    private static List<string> CollectModFiles(string[] directories, StringComparer comparer, List<ModDiscoveryIssue> issues)
    {
        var files = new HashSet<string>(comparer);
        foreach (var directory in directories)
        {
            try
            {
                if (!Directory.Exists(directory)) continue;
                foreach (var path in Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories))
                    files.Add(Path.GetFullPath(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                issues.Add(new ModDiscoveryIssue(directory, ex.Message));
            }
        }
        return files.OrderBy(path => path, comparer).ToList();
    }

    private static string Fingerprint(string[] directories, List<string> files)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var directory in directories)
            builder.Append(directory).Append('|');

        foreach (var path in files)
        {
            var info = new FileInfo(path);
            builder.Append(path).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append(':').Append(info.Length).Append(';');
        }

        return builder.ToString();
    }

    public IReadOnlyList<IRobusterMod> GetSelectedMods(IEnumerable<string> ids)
    {
        var selected = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        lock (_sync)
        {
            return _mods.Where(mod => selected.Contains(mod.Id) && mod.IsEnabled).ToArray();
        }
    }

    private void ReportIssue(string path, string message)
    {
        _issues.Add(new ModDiscoveryIssue(path, message));
        _logger.Warning($"Unable to inspect mod file '{path}': {message}");
    }
}
