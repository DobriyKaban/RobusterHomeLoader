using System.Text.Json.Serialization;
using Robuster.Engine.Content;
using SkiaSharp;

namespace Robuster.App.PackBuilder;

public sealed class RsiStateModel
{
    public required string Name { get; init; }
    public int Directions { get; init; } = 1;
    public int Frames { get; init; } = 1;
    public IReadOnlyList<double>? Delays { get; init; }
    public IReadOnlyList<int>? DirectionFrameCounts { get; init; }
    public int BaseCellIndex { get; init; }
    public string FileName { get; init; } = "";
    public bool IsAnimated => Frames > 1;
}

public sealed class RsiModel
{
    public required string CanonicalPath { get; init; }
    public required string AbsolutePath { get; init; }
    public ContentExplorer? Explorer { get; init; }
    public long VersionId { get; init; }
    public bool IsCompiledRsic { get; init; }
    public string? RsicPath { get; init; }
    public string? DbPrefix { get; init; }
    public IReadOnlyList<string> DbEntries { get; init; } = [];
    public required int Width { get; init; }
    public required int Height { get; init; }
    public string? License { get; init; }
    public string? Copyright { get; init; }
    public required IReadOnlyList<RsiStateModel> States { get; init; }
    public bool IsDatabaseSource => Explorer != null;
    public string Name => CanonicalPath.TrimEnd('/').Split('/')[^1];

    public RsiStateModel? DefaultState
    {
        get
        {
            foreach (var s in States)
            {
                if (s.Name == "icon") return s;
            }
            return States.Count > 0 ? States[0] : null;
        }
    }

    public bool HasState(string name)
    {
        foreach (var s in States)
        {
            if (s.Name == name) return true;
        }
        return false;
    }

    public async Task<byte[]?> ReadRsicBytesAsync()
    {
        if (!IsCompiledRsic) return null;
        if (Explorer != null && !string.IsNullOrEmpty(RsicPath))
            return await Explorer.ReadFileAsync(VersionId, RsicPath);
        if (!string.IsNullOrEmpty(RsicPath) && File.Exists(RsicPath))
            return await File.ReadAllBytesAsync(RsicPath);
        return File.Exists(AbsolutePath) ? await File.ReadAllBytesAsync(AbsolutePath) : null;
    }

    public byte[]? ReadRsicBytesSync()
    {
        if (!IsCompiledRsic) return null;
        if (Explorer != null && !string.IsNullOrEmpty(RsicPath))
            return Explorer.ReadFileAsync(VersionId, RsicPath).GetAwaiter().GetResult();
        if (!string.IsNullOrEmpty(RsicPath) && File.Exists(RsicPath))
            return File.ReadAllBytes(RsicPath);
        return File.Exists(AbsolutePath) ? File.ReadAllBytes(AbsolutePath) : null;
    }

    public async Task<byte[]?> ReadEntryBytesAsync(string fileName)
    {
        if (IsCompiledRsic)
        {
            var rsicBytes = await ReadRsicBytesAsync();
            return rsicBytes == null ? null : ExtractEntryFromRsic(rsicBytes, fileName);
        }

        if (Explorer != null && DbPrefix != null)
        {
            var match = DbEntries.FirstOrDefault(e =>
                string.Equals(Path.GetFileName(e), fileName, StringComparison.OrdinalIgnoreCase));
            var fullEntry = match ?? $"{DbPrefix.TrimEnd('/')}/{fileName}";
            return await Explorer.ReadFileAsync(VersionId, fullEntry);
        }

        var filePath = Path.Combine(AbsolutePath, fileName);
        return File.Exists(filePath) ? await File.ReadAllBytesAsync(filePath) : null;
    }

    public byte[]? ReadEntryBytesSync(string fileName)
    {
        if (IsCompiledRsic)
        {
            var rsicBytes = ReadRsicBytesSync();
            return rsicBytes == null ? null : ExtractEntryFromRsic(rsicBytes, fileName);
        }

        if (Explorer != null && DbPrefix != null)
        {
            var match = DbEntries.FirstOrDefault(e =>
                string.Equals(Path.GetFileName(e), fileName, StringComparison.OrdinalIgnoreCase));
            var fullEntry = match ?? $"{DbPrefix.TrimEnd('/')}/{fileName}";
            return Explorer.ReadFileAsync(VersionId, fullEntry).GetAwaiter().GetResult();
        }

        var filePath = Path.Combine(AbsolutePath, fileName);
        return File.Exists(filePath) ? File.ReadAllBytes(filePath) : null;
    }

    public async Task<IReadOnlyList<(string FileName, byte[] Bytes)>> ReadAllEntriesAsync()
    {
        var results = new List<(string, byte[])>();
        if (IsCompiledRsic)
        {
            var rsicBytes = await ReadRsicBytesAsync();
            if (rsicBytes == null) return results;

            var metaBytes = PackRsicCodec.ExtractMetaJsonBytes(rsicBytes);
            if (metaBytes != null)
                results.Add(("meta.json", metaBytes));

            using var atlas = SKBitmap.Decode(rsicBytes);
            if (atlas != null)
            {
                foreach (var st in States)
                {
                    var strip = PackRsicCodec.ExtractStateStripPng(atlas, this, st);
                    if (strip != null)
                    {
                        var outName = string.IsNullOrEmpty(st.FileName) ? $"{st.Name}.png" : st.FileName;
                        results.Add((outName, strip));
                    }
                }
            }
            return results;
        }

        if (Explorer != null)
        {
            foreach (var entry in DbEntries)
            {
                var bytes = await Explorer.ReadFileAsync(VersionId, entry);
                if (bytes != null)
                    results.Add((Path.GetFileName(entry), bytes));
            }
            return results;
        }

        if (!Directory.Exists(AbsolutePath))
            return results;

        foreach (var file in Directory.GetFiles(AbsolutePath))
            results.Add((Path.GetFileName(file), await File.ReadAllBytesAsync(file)));

        return results;
    }

    private byte[]? ExtractEntryFromRsic(byte[] rsicBytes, string fileName)
    {
        if (fileName.Equals("meta.json", StringComparison.OrdinalIgnoreCase))
            return PackRsicCodec.ExtractMetaJsonBytes(rsicBytes);

        var targetState = States.FirstOrDefault(s =>
            string.Equals(s.FileName, fileName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s.Name + ".png", fileName, StringComparison.OrdinalIgnoreCase));
        if (targetState == null)
            return null;

        using var atlas = SKBitmap.Decode(rsicBytes);
        return atlas == null ? null : PackRsicCodec.ExtractStateStripPng(atlas, this, targetState);
    }
}

public sealed class EntityModel
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    public bool Abstract { get; init; }
    public required string SourceFile { get; init; }
    public RsiModel? MainRsi { get; init; }
    public string? MainState { get; init; }
    public IReadOnlyList<RsiModel> Sprites { get; init; } = [];
}

public enum ReplacementKind
{
    StatePng,
    StateFromGame,
    WholeRsiFromGame,
    WholeRsiFromFolder
}

public sealed class ReplacementDef
{
    public string TargetRsi { get; set; } = "";
    public string? TargetState { get; set; }
    public int? TargetDirection { get; set; }
    public ReplacementKind Kind { get; set; }
    public string? SourceRsi { get; set; }
    public string? SourceState { get; set; }
    public int? SourceDirection { get; set; }
    public string? SourcePngPath { get; set; }
    public string? SourceFolder { get; set; }

    public static string DirectionLabel(int dir) => dir switch
    {
        0 => "Юг",
        1 => "Север",
        2 => "Восток",
        3 => "Запад",
        4 => "ЮВ",
        5 => "ЮЗ",
        6 => "СВ",
        7 => "СЗ",
        _ => $"Напр. {dir}"
    };

    public string Describe()
    {
        var dirSuffix = TargetDirection is { } td ? $" • {DirectionLabel(td)}" : "";
        var target = TargetRsi + (TargetState != null ? $" [{TargetState}{dirSuffix}]" : "");
        var srcDirSuffix = SourceDirection is { } sd ? $" • {DirectionLabel(sd)}" : "";
        return Kind switch
        {
            ReplacementKind.StatePng => $"{target} <- PNG",
            ReplacementKind.StateFromGame => $"{target} <- {SourceRsi} [{SourceState}{srcDirSuffix}]",
            ReplacementKind.WholeRsiFromGame => $"{target} <- {SourceRsi}",
            ReplacementKind.WholeRsiFromFolder => $"{target} <- {SourceFolder}",
            _ => target
        };
    }
}

public sealed class PackProject
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string Target { get; set; } = "";
    public string? IconPngPath { get; set; }
    public string GameRoot { get; set; } = "";
    public List<ReplacementDef> Replacements { get; set; } = [];
}

public sealed class PackBuilderSettings
{
    [JsonPropertyName("gameRoot")]
    public string GameRoot { get; set; } = "";

    [JsonPropertyName("outputDir")]
    public string OutputDir { get; set; } = "";

    [JsonPropertyName("lastProjectFile")]
    public string? LastProjectFile { get; set; }
}

public sealed class PackGameIndex
{
    public IReadOnlyList<RsiModel> Rsis { get; init; } = [];
    public IReadOnlyList<EntityModel> Entities { get; init; } = [];
    public Dictionary<string, RsiModel> RsiByCanonical { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, EntityModel> EntityById { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string SourceLocation { get; init; } = "";

    public static string NormalizeSpritePath(string raw)
    {
        var p = raw.Replace('\\', '/').Trim();
        if (string.IsNullOrEmpty(p)) return "";
        if (!p.StartsWith('/'))
        {
            if (!p.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase))
                p = "Textures/" + p;
            p = "/" + p;
        }
        return p;
    }
}

