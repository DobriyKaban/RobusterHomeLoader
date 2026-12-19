using System.Text;
using System.Text.Json;
using Robuster.Engine.Content;

namespace Robuster.App.PackBuilder;

public sealed class PackGameIndexer
{
    private sealed record EntityRecord(
        string Id,
        string? Name,
        List<string> Parents,
        bool Abstract,
        string File,
        List<(string Rsi, string? State)> Sprites);

    public async Task<PackGameIndex> BuildFromDirectoryAsync(
        string gameRoot,
        IProgress<(int current, int total, string label)>? progress,
        CancellationToken ct = default)
    {
        var texturesDir = Path.Combine(gameRoot, "Resources", "Textures");
        if (!Directory.Exists(texturesDir))
            texturesDir = Path.Combine(gameRoot, "Textures");

        var protoRoot = Path.Combine(gameRoot, "Resources", "Prototypes");
        if (!Directory.Exists(protoRoot))
            protoRoot = Path.Combine(gameRoot, "Prototypes");

        var rsiDirs = Directory.Exists(texturesDir)
            ? Directory.EnumerateDirectories(texturesDir, "*.rsi", SearchOption.AllDirectories).ToList()
            : [];

        var rsicFiles = Directory.Exists(texturesDir)
            ? Directory.EnumerateFiles(texturesDir, "*.rsic", SearchOption.AllDirectories).ToList()
            : [];

        var ymlFiles = Directory.Exists(protoRoot)
            ? Directory.EnumerateFiles(protoRoot, "*.yml", SearchOption.AllDirectories)
                .Where(f => IsEntityProtoPath(Path.GetRelativePath(protoRoot, f)))
                .ToList()
            : [];

        var rsiList = new List<RsiModel>(rsiDirs.Count + rsicFiles.Count);
        var records = new List<EntityRecord>();
        var scan = new ScanState(rsiDirs.Count + rsicFiles.Count + ymlFiles.Count, progress);

        var rsiTask = Task.Run(() =>
        {
            foreach (var dir in rsiDirs)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var metaPath = Path.Combine(dir, "meta.json");
                    if (File.Exists(metaPath))
                    {
                        var metaBytes = File.ReadAllBytes(metaPath);
                        var canonical = CanonicalFromDisk(gameRoot, dir);
                        var rsi = ParseRsiMeta(metaBytes, canonical, Path.GetFullPath(dir), null, 0, false, null, null, []);
                        if (rsi != null)
                        {
                            lock (rsiList) rsiList.Add(rsi);
                        }
                    }
                }
                catch
                {
                }
                scan.Step("RSI " + Path.GetFileName(dir));
            }

            foreach (var rsicPath in rsicFiles)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var bytes = File.ReadAllBytes(rsicPath);
                    var metaBytes = PackRsicCodec.ExtractMetaJsonBytes(bytes);
                    if (metaBytes != null)
                    {
                        var canonical = NormalizeRsicCanonical(CanonicalFromDisk(gameRoot, rsicPath));
                        var full = Path.GetFullPath(rsicPath);
                        var rsi = ParseRsiMeta(metaBytes, canonical, full, null, 0, true, full, null, []);
                        if (rsi != null)
                        {
                            lock (rsiList) rsiList.Add(rsi);
                        }
                    }
                }
                catch
                {
                }
                scan.Step("RSIC " + Path.GetFileName(rsicPath));
            }
        }, ct);

        var entTask = Task.Run(() =>
        {
            foreach (var file in ymlFiles)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var text = File.ReadAllText(file, Encoding.UTF8);
                    var parsed = ParseProtoYaml(text, file);
                    if (parsed.Count > 0)
                    {
                        lock (records) records.AddRange(parsed);
                    }
                }
                catch
                {
                }
                scan.Step("YML " + Path.GetFileName(file));
            }
        }, ct);

        await Task.WhenAll(rsiTask, entTask);
        return AssembleIndex(rsiList, records, Path.GetFullPath(gameRoot));
    }

    public async Task<PackGameIndex> BuildFromContentDbAsync(
        ContentExplorer explorer,
        long versionId,
        string sourceLabel,
        IProgress<(int current, int total, string label)>? progress,
        CancellationToken ct = default)
    {
        var allPaths = await explorer.GetAllPathsAsync(versionId, ct);
        var rsiFolderEntries = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var metaPathToPrefix = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rsicCanonicalMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ymlPathSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in allPaths)
        {
            var norm = NormalizeDbRelative(rawPath);

            if (norm.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase))
            {
                if (norm.EndsWith(".rsic", StringComparison.OrdinalIgnoreCase))
                {
                    rsicCanonicalMap[rawPath] = "/" + norm[..^1];
                    continue;
                }

                var rsiIdx = norm.IndexOf(".rsi/", StringComparison.OrdinalIgnoreCase);
                if (rsiIdx > 0)
                {
                    var rsiPrefix = norm[..(rsiIdx + 4)];
                    if (!rsiFolderEntries.TryGetValue(rsiPrefix, out var entries))
                    {
                        entries = [];
                        rsiFolderEntries[rsiPrefix] = entries;
                    }
                    entries.Add(rawPath);
                    if (string.Equals(Path.GetFileName(norm), "meta.json", StringComparison.OrdinalIgnoreCase))
                        metaPathToPrefix[rawPath] = rsiPrefix;
                    continue;
                }
            }

            if (norm.StartsWith("Prototypes/", StringComparison.OrdinalIgnoreCase) &&
                norm.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) &&
                IsEntityProtoPath(norm["Prototypes/".Length..]))
            {
                ymlPathSet.Add(rawPath);
            }
        }

        var total = rsicCanonicalMap.Count + metaPathToPrefix.Count + ymlPathSet.Count;
        var scan = new ScanState(total, progress);
        var rsiList = new List<RsiModel>(rsicCanonicalMap.Count + metaPathToPrefix.Count);
        var records = new List<EntityRecord>();

        bool ShouldRead(string path) =>
            rsicCanonicalMap.ContainsKey(path) ||
            metaPathToPrefix.ContainsKey(path) ||
            ymlPathSet.Contains(path);

        await explorer.ReadMatchingFilesAsync(versionId, ShouldRead, (path, bytes) =>
        {
            if (rsicCanonicalMap.TryGetValue(path, out var rsicCanonical))
            {
                try
                {
                    var metaBytes = PackRsicCodec.ExtractMetaJsonBytes(bytes);
                    if (metaBytes != null)
                    {
                        var rsi = ParseRsiMeta(metaBytes, rsicCanonical, rsicCanonical, explorer, versionId, true, path, null, []);
                        if (rsi != null) rsiList.Add(rsi);
                    }
                }
                catch
                {
                }
                scan.Step("RSIC " + rsicCanonical);
                return;
            }

            if (metaPathToPrefix.TryGetValue(path, out var rsiPrefix))
            {
                try
                {
                    var canonical = "/" + rsiPrefix.TrimStart('/');
                    var dbPrefix = path[..path.LastIndexOf('/')];
                    var entries = rsiFolderEntries.TryGetValue(rsiPrefix, out var e) ? e : [];
                    var rsi = ParseRsiMeta(bytes, canonical, canonical, explorer, versionId, false, null, dbPrefix, entries);
                    if (rsi != null) rsiList.Add(rsi);
                }
                catch
                {
                }
                scan.Step("RSI " + rsiPrefix);
                return;
            }

            if (ymlPathSet.Contains(path))
            {
                try
                {
                    var text = Encoding.UTF8.GetString(bytes);
                    var parsed = ParseProtoYaml(text, path);
                    if (parsed.Count > 0)
                        records.AddRange(parsed);
                }
                catch
                {
                }
                scan.Step("YML " + Path.GetFileName(path));
            }
        }, ct);

        return AssembleIndex(rsiList, records, sourceLabel);
    }

    private static string NormalizeDbRelative(string rawPath)
    {
        var norm = rawPath.Replace('\\', '/').TrimStart('/');
        if (norm.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
            norm = norm["Resources/".Length..];
        return norm;
    }

    private static bool IsEntityProtoPath(string relativeFromPrototypes)
    {
        var norm = relativeFromPrototypes.Replace('\\', '/').TrimStart('/');
        return norm.StartsWith("Entities/", StringComparison.OrdinalIgnoreCase) ||
               norm.Contains("/Entities/", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeRsicCanonical(string canonical) =>
        canonical.EndsWith(".rsic", StringComparison.OrdinalIgnoreCase)
            ? canonical[..^1]
            : canonical;

    private static string CanonicalFromDisk(string gameRoot, string dir)
    {
        var relative = Path.GetRelativePath(gameRoot, dir).Replace('\\', '/').Trim();
        if (relative.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase))
            relative = relative["Resources/".Length..];
        else if (relative.StartsWith("Resources", StringComparison.OrdinalIgnoreCase))
            relative = relative["Resources".Length..];
        return "/" + relative.TrimStart('/');
    }

    private static PackGameIndex AssembleIndex(List<RsiModel> rsiList, List<EntityRecord> records, string sourceLocation)
    {
        var byCanonical = rsiList
            .GroupBy(x => x.CanonicalPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(r => r.IsCompiledRsic ? 1 : 0).First())
            .ToDictionary(x => x.CanonicalPath, StringComparer.OrdinalIgnoreCase);

        var byId = new Dictionary<string, EntityRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in records)
        {
            if (r.Id.Length > 0 && !byId.ContainsKey(r.Id))
                byId[r.Id] = r;
        }

        var entityModels = new List<EntityModel>(records.Count);
        foreach (var r in records)
        {
            if (r.Id.Length == 0) continue;

            var chain = new List<EntityRecord>();
            var walked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { r.Id };
            var queue = new Queue<EntityRecord>();
            queue.Enqueue(r);

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                chain.Add(cur);
                foreach (var parentId in cur.Parents)
                {
                    if (!string.IsNullOrEmpty(parentId) && walked.Add(parentId) && byId.TryGetValue(parentId, out var p))
                        queue.Enqueue(p);
                }
            }

            var sprites = new List<RsiModel>();
            RsiModel? main = null;
            string? mainState = null;

            foreach (var node in chain)
            {
                foreach (var (rsiPath, stateName) in node.Sprites)
                {
                    var canonical = PackGameIndex.NormalizeSpritePath(rsiPath);
                    if (!byCanonical.TryGetValue(canonical, out var rsi)) continue;
                    if (sprites.All(x => !string.Equals(x.CanonicalPath, canonical, StringComparison.OrdinalIgnoreCase)))
                        sprites.Add(rsi);
                    main ??= rsi;
                    mainState ??= stateName;
                }
                if (main != null) break;
            }

            entityModels.Add(new EntityModel
            {
                Id = r.Id,
                Name = r.Name,
                Abstract = r.Abstract,
                SourceFile = r.File,
                MainRsi = main,
                MainState = mainState,
                Sprites = sprites
            });
        }

        return new PackGameIndex
        {
            Rsis = byCanonical.Values.OrderBy(x => x.CanonicalPath, StringComparer.OrdinalIgnoreCase).ToList(),
            Entities = entityModels,
            RsiByCanonical = byCanonical,
            EntityById = entityModels
                .Where(e => e.Id.Length > 0)
                .GroupBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
            SourceLocation = sourceLocation
        };
    }

    private static RsiModel? ParseRsiMeta(
        byte[] metaBytes,
        string canonical,
        string absolutePath,
        ContentExplorer? explorer,
        long versionId,
        bool isCompiledRsic,
        string? rsicPath,
        string? dbPrefix,
        IReadOnlyList<string> dbEntries)
    {
        var meta = JsonSerializer.Deserialize<JsonElement>(metaBytes);
        if (meta.ValueKind != JsonValueKind.Object) return null;

        var size = meta.TryGetProperty("size", out var s) ? s : default;
        var width = size.ValueKind == JsonValueKind.Object && size.TryGetProperty("x", out var wx) ? Math.Max(1, wx.GetInt32()) : 32;
        var height = size.ValueKind == JsonValueKind.Object && size.TryGetProperty("y", out var wy) ? Math.Max(1, wy.GetInt32()) : 32;

        var license = meta.TryGetProperty("license", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        var copyright = meta.TryGetProperty("copyright", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;

        var states = new List<RsiStateModel>();
        if (meta.TryGetProperty("states", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            string? runningName = null;
            var runIdx = 0;
            var baseCellIndex = 0;

            foreach (var st in arr.EnumerateArray())
            {
                if (st.ValueKind != JsonValueKind.Object || !st.TryGetProperty("name", out var n)) continue;
                var name = n.GetString();
                if (string.IsNullOrEmpty(name)) continue;

                var directions = st.TryGetProperty("directions", out var d) && d.ValueKind == JsonValueKind.Number
                    ? Math.Max(1, d.GetInt32())
                    : 1;

                List<double>? primaryDelays = null;
                List<int>? dirFrameCounts = null;

                if (st.TryGetProperty("delays", out var dl) && dl.ValueKind == JsonValueKind.Array)
                {
                    var items = dl.EnumerateArray().ToList();
                    if (items.Count > 0 && items[0].ValueKind == JsonValueKind.Array)
                    {
                        dirFrameCounts = [];
                        foreach (var dirArr in items)
                        {
                            if (dirArr.ValueKind != JsonValueKind.Array) continue;
                            var dirDelays = new List<double>();
                            foreach (var val in dirArr.EnumerateArray())
                            {
                                if (val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out var v))
                                    dirDelays.Add(v);
                            }
                            primaryDelays ??= dirDelays;
                            dirFrameCounts.Add(Math.Max(1, dirDelays.Count));
                        }
                    }
                    else if (items.Count > 0)
                    {
                        primaryDelays = [];
                        foreach (var val in items)
                        {
                            if (val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out var v))
                                primaryDelays.Add(v);
                        }
                    }
                }

                var frames = Math.Max(1, primaryDelays?.Count ?? 1);
                if (dirFrameCounts != null && dirFrameCounts.Count > 0)
                    frames = Math.Max(frames, dirFrameCounts.Max());

                if (string.Equals(name, runningName, StringComparison.Ordinal)) runIdx++;
                else { runningName = name; runIdx = 0; }

                var fileName = runIdx == 0 ? $"{name}.png" : $"{name} {runIdx}.png";
                states.Add(new RsiStateModel
                {
                    Name = name,
                    Directions = directions,
                    Frames = frames,
                    Delays = primaryDelays,
                    DirectionFrameCounts = dirFrameCounts,
                    BaseCellIndex = baseCellIndex,
                    FileName = fileName
                });

                if (dirFrameCounts != null && dirFrameCounts.Count > 0)
                {
                    for (var i = 0; i < directions; i++)
                    {
                        var cnt = i < dirFrameCounts.Count ? dirFrameCounts[i] : dirFrameCounts[^1];
                        baseCellIndex += Math.Max(1, cnt);
                    }
                }
                else
                {
                    baseCellIndex += directions * frames;
                }
            }
        }

        return new RsiModel
        {
            CanonicalPath = canonical,
            AbsolutePath = absolutePath,
            Explorer = explorer,
            VersionId = versionId,
            IsCompiledRsic = isCompiledRsic,
            RsicPath = rsicPath,
            DbPrefix = dbPrefix,
            DbEntries = dbEntries,
            Width = width,
            Height = height,
            License = license,
            Copyright = copyright,
            States = states
        };
    }

    private static List<EntityRecord> ParseProtoYaml(string yamlText, string file)
    {
        var results = new List<EntityRecord>();
        var lines = yamlText.Split('\n');

        var inEntity = false;
        var entityIndent = 0;
        var id = "";
        string? name = null;
        var parents = new List<string>();
        var isAbstract = false;
        var sprites = new List<(string Rsi, string? State)>();

        var readingParents = false;
        var inComponents = false;
        var compIndent = 0;
        var inSpriteComp = false;
        string? compSprite = null;
        string? compState = null;

        void FlushSpriteComp()
        {
            if (inSpriteComp && !string.IsNullOrWhiteSpace(compSprite))
                sprites.Add((compSprite.Trim(), compState));
            inSpriteComp = false;
            compSprite = null;
            compState = null;
        }

        void FlushEntity()
        {
            FlushSpriteComp();
            if (inEntity && id.Length > 0)
                results.Add(new EntityRecord(id, name, parents, isAbstract, file, sprites));
            inEntity = false;
            id = "";
            name = null;
            parents = [];
            isAbstract = false;
            sprites = [];
            readingParents = false;
            inComponents = false;
        }

        foreach (var rawLine in lines)
        {
            var clean = StripYamlComment(rawLine).TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(clean)) continue;

            var indent = CountLeadingSpaces(clean);
            var trimmed = clean.TrimStart();

            if (trimmed.StartsWith("---", StringComparison.Ordinal))
            {
                FlushEntity();
                continue;
            }

            if (trimmed.StartsWith("- type:", StringComparison.Ordinal))
            {
                var after = UnquoteValue(trimmed["- type:".Length..]);
                if (indent <= entityIndent || !inEntity)
                {
                    if (string.Equals(after, "entity", StringComparison.OrdinalIgnoreCase))
                    {
                        FlushEntity();
                        inEntity = true;
                        entityIndent = indent;
                    }
                    else if (inEntity && indent <= entityIndent)
                    {
                        FlushEntity();
                    }
                    continue;
                }

                if (inComponents && indent <= compIndent + 2)
                {
                    FlushSpriteComp();
                    inSpriteComp = after is "Sprite" or "Item" or "Icon";
                    compIndent = indent;
                    continue;
                }
            }

            if (!inEntity) continue;

            if (readingParents)
            {
                if (trimmed.StartsWith("- ", StringComparison.Ordinal))
                {
                    var p = UnquoteValue(trimmed[2..]);
                    if (!string.IsNullOrWhiteSpace(p)) parents.Add(p);
                    continue;
                }
                readingParents = false;
            }

            if (inComponents && indent <= entityIndent + 1 && !trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                FlushSpriteComp();
                inComponents = false;
            }

            var colon = trimmed.IndexOf(':');
            if (colon <= 0) continue;

            var key = trimmed[..colon].Trim();
            var val = trimmed[(colon + 1)..].Trim();

            if (!inComponents && indent <= entityIndent + 4)
            {
                switch (key)
                {
                    case "id":
                        id = UnquoteValue(val);
                        break;
                    case "name":
                        name = UnquoteValue(val);
                        break;
                    case "abstract":
                        isAbstract = val is "true" or "True" or "1" or "yes";
                        break;
                    case "parent":
                        if (string.IsNullOrEmpty(val))
                            readingParents = true;
                        else
                            ParseParentsList(val, parents);
                        break;
                    case "components":
                        inComponents = true;
                        compIndent = indent + 2;
                        break;
                }
                continue;
            }

            if (inComponents && inSpriteComp)
            {
                var cleanKey = key.StartsWith("- ", StringComparison.Ordinal) ? key[2..].Trim() : key;
                if (cleanKey == "sprite" && !string.IsNullOrEmpty(val))
                    compSprite = UnquoteValue(val);
                else if (cleanKey == "state" && !string.IsNullOrEmpty(val) && string.IsNullOrEmpty(compState))
                    compState = UnquoteValue(val);
            }
        }

        FlushEntity();
        return results;
    }

    private static void ParseParentsList(string val, List<string> target)
    {
        var trimmed = val.Trim();
        if (trimmed.StartsWith('['))
        {
            var inner = trimmed.Trim('[', ']');
            foreach (var part in inner.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var cleaned = UnquoteValue(part);
                if (!string.IsNullOrWhiteSpace(cleaned))
                    target.Add(cleaned);
            }
            return;
        }

        var single = UnquoteValue(trimmed);
        if (!string.IsNullOrWhiteSpace(single))
            target.Add(single);
    }

    private static string UnquoteValue(string raw)
    {
        var v = raw.Trim();
        if (v.Length >= 2 && ((v[0] == '"' && v[^1] == '"') || (v[0] == '\'' && v[^1] == '\'')))
            return v[1..^1];
        return v;
    }

    private static int CountLeadingSpaces(string line)
    {
        var n = 0;
        while (n < line.Length && line[n] == ' ') n++;
        return n;
    }

    private static string StripYamlComment(string line)
    {
        var inSingle = false;
        var inDouble = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '\'' && !inDouble) inSingle = !inSingle;
            else if (ch == '"' && !inSingle) inDouble = !inDouble;
            else if (ch == '#' && !inSingle && !inDouble && (i == 0 || char.IsWhiteSpace(line[i - 1])))
                return line[..i];
        }
        return line;
    }

    private sealed class ScanState(int total, IProgress<(int current, int total, string label)>? progress)
    {
        private int _i;

        public void Step(string label)
        {
            var cur = Interlocked.Increment(ref _i);
            progress?.Report((cur, Math.Max(total, 1), label));
        }
    }
}
