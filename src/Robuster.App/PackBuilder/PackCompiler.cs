using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SkiaSharp;

namespace Robuster.App.PackBuilder;

public sealed record CompileRequest(
    string PackName,
    string Author,
    string Version,
    string Description,
    string Target,
    string? IconPngPath,
    IReadOnlyList<ReplacementDef> Replacements);

public sealed record CompileResult(
    bool Success,
    string OutputPath,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);

public static class PackCompiler
{
    public static PackGameIndex? Index { get; set; }

    public static Task<CompileResult> CompileZipAsync(
        CompileRequest request,
        string outputZipPath,
        IProgress<string>? log,
        CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputZipPath)!);
            await using var fs = new FileStream(outputZipPath, FileMode.Create, FileAccess.Write);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
            await BuildIntoAsync(zip, request, log, ct);
            return outputZipPath;
        }, request, outputZipPath, log, ct);

    public static Task<CompileResult> ExportFolderAsync(
        CompileRequest request,
        string outputDir,
        IProgress<string>? log,
        CancellationToken ct = default) =>
        RunAsync(async () =>
        {
            var packFolderName = SafePackFolder(request);
            var packRoot = Path.Combine(outputDir, packFolderName);
            if (Directory.Exists(packRoot)) Directory.Delete(packRoot, true);
            Directory.CreateDirectory(packRoot);

            await BuildFolderAsync(packRoot, request, log, ct);
            return packRoot;
        }, request, outputDir, log, ct);

    private static async Task<CompileResult> RunAsync(
        Func<Task<string>> body,
        CompileRequest request,
        string outputDesc,
        IProgress<string>? log,
        CancellationToken ct)
    {
        var index = Index;
        if (index == null || string.IsNullOrEmpty(index.SourceLocation))
            return new CompileResult(false, outputDesc, [],
                ["Индекс игры не найден. Выбери источник и дождись сканирования."]);

        var warnings = new List<string>();
        try
        {
            ct.ThrowIfCancellationRequested();
            var path = await body();
            log?.Report($"Готово: {path}");
            return new CompileResult(true, path, warnings, []);
        }
        catch (OperationCanceledException)
        {
            return new CompileResult(false, outputDesc, warnings, ["Компиляция отменена."]);
        }
        catch (Exception ex)
        {
            return new CompileResult(false, outputDesc, warnings, [ex.Message]);
        }
    }

    public static string SafePackFolder(CompileRequest request)
    {
        var name = string.IsNullOrWhiteSpace(request.PackName) ? "RobusterPack" : request.PackName;
        return SanitizeFolderName(name);
    }

    private static async Task BuildIntoAsync(
        ZipArchive zip,
        CompileRequest request,
        IProgress<string>? log,
        CancellationToken ct)
    {
        var index = Index!;
        var folder = SafePackFolder(request);

        WriteBytesEntry(zip, $"{folder}/meta.json", Encoding.UTF8.GetBytes(BuildMeta(request)));
        if (!string.IsNullOrEmpty(request.IconPngPath) && File.Exists(request.IconPngPath))
        {
            AddFileEntry(zip, $"{folder}/icon.png", request.IconPngPath);
            log?.Report("• icon.png: " + Path.GetFileName(request.IconPngPath));
        }

        var stateOverrides = await ComposeStateOverridesAsync(request, index, log, ct);
        var modifiedRsis = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, _) in stateOverrides)
        {
            if (!modifiedRsis.TryGetValue(key.RsiCanonical, out var files))
            {
                files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                modifiedRsis[key.RsiCanonical] = files;
            }
            files.Add(key.FileName);
        }

        var touchedWhole = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rep in request.Replacements)
        {
            ct.ThrowIfCancellationRequested();
            if (rep.Kind is not (ReplacementKind.WholeRsiFromGame or ReplacementKind.WholeRsiFromFolder))
                continue;
            try
            {
                if (!index.RsiByCanonical.TryGetValue(rep.TargetRsi, out var targetRsi))
                    throw new InvalidOperationException("нет в индексе игры");
                var prefix = ResourcesPrefix(folder, rep.TargetRsi);
                touchedWhole.Add(targetRsi.CanonicalPath);
                await WriteWholeRsiZipAsync(zip, rep, targetRsi, prefix, index, log);
            }
            catch (Exception ex)
            {
                log?.Report($"Пропущено {rep.Describe()}: {ex.Message}");
            }
        }

        foreach (var (rsiCanonical, skipFiles) in modifiedRsis)
        {
            ct.ThrowIfCancellationRequested();
            if (touchedWhole.Contains(rsiCanonical)) continue;
            if (!index.RsiByCanonical.TryGetValue(rsiCanonical, out var targetRsi)) continue;
            var prefix = ResourcesPrefix(folder, rsiCanonical);
            await WriteRsiBaselineZipAsync(zip, targetRsi, prefix, skipFiles);
        }

        foreach (var ((rsiCanonical, fileName), pngBytes) in stateOverrides)
        {
            ct.ThrowIfCancellationRequested();
            var prefix = ResourcesPrefix(folder, rsiCanonical);
            WriteBytesEntry(zip, $"{prefix}/{fileName}", pngBytes);
        }
    }

    private static async Task BuildFolderAsync(
        string packRoot,
        CompileRequest request,
        IProgress<string>? log,
        CancellationToken ct)
    {
        var index = Index!;

        await File.WriteAllTextAsync(Path.Combine(packRoot, "meta.json"), BuildMeta(request), new UTF8Encoding(false), ct);
        if (!string.IsNullOrEmpty(request.IconPngPath) && File.Exists(request.IconPngPath))
            File.Copy(request.IconPngPath, Path.Combine(packRoot, "icon.png"), true);

        var stateOverrides = await ComposeStateOverridesAsync(request, index, log, ct);
        var modifiedRsis = new HashSet<string>(
            stateOverrides.Keys.Select(k => k.RsiCanonical),
            StringComparer.OrdinalIgnoreCase);

        var touchedWhole = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rep in request.Replacements)
        {
            ct.ThrowIfCancellationRequested();
            if (rep.Kind is not (ReplacementKind.WholeRsiFromGame or ReplacementKind.WholeRsiFromFolder))
                continue;
            try
            {
                if (!index.RsiByCanonical.TryGetValue(rep.TargetRsi, out var targetRsi))
                    throw new InvalidOperationException("нет в индексе игры");
                var destDir = Path.Combine(packRoot, "Resources", rep.TargetRsi.TrimStart('/').TrimEnd('/'));
                touchedWhole.Add(targetRsi.CanonicalPath);
                await WriteWholeRsiFolderAsync(destDir, rep, targetRsi, index, log);
            }
            catch (Exception ex)
            {
                log?.Report($"Пропущено {rep.Describe()}: {ex.Message}");
            }
        }

        foreach (var rsiCanonical in modifiedRsis)
        {
            ct.ThrowIfCancellationRequested();
            if (touchedWhole.Contains(rsiCanonical)) continue;
            if (!index.RsiByCanonical.TryGetValue(rsiCanonical, out var targetRsi)) continue;
            var destDir = Path.Combine(packRoot, "Resources", rsiCanonical.TrimStart('/').TrimEnd('/'));
            await WriteRsiBaselineFolderAsync(destDir, targetRsi);
        }

        foreach (var ((rsiCanonical, fileName), pngBytes) in stateOverrides)
        {
            ct.ThrowIfCancellationRequested();
            var destDir = Path.Combine(packRoot, "Resources", rsiCanonical.TrimStart('/').TrimEnd('/'));
            Directory.CreateDirectory(destDir);
            await File.WriteAllBytesAsync(Path.Combine(destDir, fileName), pngBytes, ct);
        }
    }

    private sealed record StateKey(string RsiCanonical, string FileName);

    private static async Task<Dictionary<StateKey, byte[]>> ComposeStateOverridesAsync(
        CompileRequest request,
        PackGameIndex index,
        IProgress<string>? log,
        CancellationToken ct)
    {
        var canvases = new Dictionary<StateKey, SKBitmap>();
        try
        {
            foreach (var rep in request.Replacements)
            {
                ct.ThrowIfCancellationRequested();
                if (rep.Kind is not (ReplacementKind.StatePng or ReplacementKind.StateFromGame))
                    continue;

                try
                {
                    if (!index.RsiByCanonical.TryGetValue(rep.TargetRsi, out var targetRsi))
                        throw new InvalidOperationException("нет в индексе игры");

                    var targetState = GetTargetState(targetRsi, rep);
                    var stateFile = StateFileFor(targetState);
                    var key = new StateKey(targetRsi.CanonicalPath, stateFile);

                    if (!canvases.TryGetValue(key, out var targetBitmap))
                    {
                        targetBitmap = await CreateBaselineStateBitmapAsync(targetRsi, targetState);
                        canvases[key] = targetBitmap;
                    }

                    if (rep.Kind == ReplacementKind.StateFromGame)
                    {
                        var sourceRsi = GetSourceRsi(index, rep);
                        var srcState = GetSourceState(sourceRsi, rep);
                        var raw = await sourceRsi.ReadEntryBytesAsync(StateFileFor(srcState));
                        if (raw == null || raw.Length == 0)
                            throw new InvalidOperationException("нет файла у состояния источника");
                        using var src = SKBitmap.Decode(raw) ?? throw new InvalidOperationException("повреждённый PNG источника");
                        CompositeStateFromGame(targetBitmap, src, srcState, targetRsi, targetState, rep.TargetDirection, rep.SourceDirection);
                        log?.Report("• " + rep.Describe());
                    }
                    else
                    {
                        var png = rep.SourcePngPath!;
                        if (!File.Exists(png))
                            throw new InvalidOperationException("PNG не найден");
                        using var raw = SKBitmap.Decode(png) ?? throw new InvalidOperationException("не удалось прочитать PNG");
                        CompositeStateFromPng(targetBitmap, raw, targetRsi, targetState, rep.TargetDirection);
                        log?.Report("• " + rep.Describe());
                    }
                }
                catch (Exception ex)
                {
                    log?.Report($"Пропущено {rep.Describe()}: {ex.Message}");
                }
            }

            var encoded = new Dictionary<StateKey, byte[]>(canvases.Count);
            foreach (var (key, bmp) in canvases)
            {
                using var image = SKImage.FromBitmap(bmp);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                encoded[key] = data.ToArray();
            }
            return encoded;
        }
        finally
        {
            foreach (var bmp in canvases.Values)
                bmp.Dispose();
        }
    }

    private static async Task<SKBitmap> CreateBaselineStateBitmapAsync(RsiModel targetRsi, RsiStateModel targetState)
    {
        var cellW = Math.Max(1, targetRsi.Width);
        var cellH = Math.Max(1, targetRsi.Height);
        var cols = Math.Max(1, targetState.Frames);
        var rows = Math.Max(1, targetState.Directions);

        var target = new SKBitmap(cellW * cols, cellH * rows, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Transparent);

        var raw = await targetRsi.ReadEntryBytesAsync(StateFileFor(targetState));
        if (raw is { Length: > 0 })
        {
            using var existing = SKBitmap.Decode(raw);
            if (existing != null)
            {
                using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
                canvas.DrawBitmap(existing, SKRect.Create(0, 0, existing.Width, existing.Height), SKRect.Create(0, 0, target.Width, target.Height), paint);
            }
        }

        return target;
    }

    private static void CompositeStateFromGame(
        SKBitmap target,
        SKBitmap src,
        RsiStateModel srcState,
        RsiModel targetRsi,
        RsiStateModel targetState,
        int? targetDirection,
        int? sourceDirection)
    {
        var cellW = Math.Max(1, targetRsi.Width);
        var cellH = Math.Max(1, targetRsi.Height);
        var cols = Math.Max(1, targetState.Frames);
        var rows = Math.Max(1, targetState.Directions);

        var srcCols = Math.Max(1, srcState.Frames);
        var srcRows = Math.Max(1, srcState.Directions);
        var sw = src.Width / (double)srcCols;
        var sh = src.Height / (double)srcRows;

        var startRow = targetDirection is { } td ? Math.Clamp(td, 0, rows - 1) : 0;
        var endRow = targetDirection.HasValue ? startRow : rows - 1;

        using var canvas = new SKCanvas(target);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };

        for (var r = startRow; r <= endRow; r++)
        {
            canvas.Save();
            canvas.ClipRect(SKRect.Create(0, r * cellH, cellW * cols, cellH));
            canvas.Clear(SKColors.Transparent);

            var sr = sourceDirection is { } sd ? Math.Clamp(sd, 0, srcRows - 1) : r % srcRows;
            for (var c = 0; c < cols; c++)
            {
                var sc = c % srcCols;
                var cx = (float)Math.Round(sc * sw);
                var cy = (float)Math.Round(sr * sh);
                var cw = Math.Max(1f, (float)Math.Round(Math.Min(sw, src.Width - cx)));
                var ch = Math.Max(1f, (float)Math.Round(Math.Min(sh, src.Height - cy)));

                var srcRect = SKRect.Create(cx, cy, cw, ch);
                var dstRect = SKRect.Create(c * cellW, r * cellH, cellW, cellH);
                canvas.DrawBitmap(src, srcRect, dstRect, paint);
            }

            canvas.Restore();
        }
    }

    private static void CompositeStateFromPng(
        SKBitmap target,
        SKBitmap raw,
        RsiModel targetRsi,
        RsiStateModel targetState,
        int? targetDirection)
    {
        var cellW = Math.Max(1, targetRsi.Width);
        var cellH = Math.Max(1, targetRsi.Height);
        var cols = Math.Max(1, targetState.Frames);
        var rows = Math.Max(1, targetState.Directions);

        var startRow = targetDirection is { } td ? Math.Clamp(td, 0, rows - 1) : 0;
        var endRow = targetDirection.HasValue ? startRow : rows - 1;
        var stripMatch = targetDirection.HasValue && raw.Width == cellW * cols && raw.Height == cellH;

        using var canvas = new SKCanvas(target);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };

        for (var r = startRow; r <= endRow; r++)
        {
            canvas.Save();
            canvas.ClipRect(SKRect.Create(0, r * cellH, cellW * cols, cellH));
            canvas.Clear(SKColors.Transparent);

            for (var c = 0; c < cols; c++)
            {
                var srcRect = stripMatch
                    ? SKRect.Create(c * cellW, 0, cellW, cellH)
                    : SKRect.Create(0, 0, raw.Width, raw.Height);
                var dstRect = SKRect.Create(c * cellW, r * cellH, cellW, cellH);
                canvas.DrawBitmap(raw, srcRect, dstRect, paint);
            }

            canvas.Restore();
        }
    }

    private static async Task WriteWholeRsiZipAsync(
        ZipArchive zip,
        ReplacementDef rep,
        RsiModel targetRsi,
        string prefix,
        PackGameIndex index,
        IProgress<string>? log)
    {
        if (rep.Kind == ReplacementKind.WholeRsiFromGame)
        {
            var sourceRsi = GetSourceRsi(index, rep);
            log?.Report($"• {rep.TargetRsi} целиком <- {rep.SourceRsi}");
            foreach (var (fileName, bytes) in await sourceRsi.ReadAllEntriesAsync())
                WriteBytesEntry(zip, $"{prefix}/{fileName}", bytes);
            return;
        }

        var src = GetSourceFolder(rep);
        log?.Report($"• {rep.TargetRsi} целиком <- {src}");
        var srcMeta = Path.Combine(src, "meta.json");
        if (File.Exists(srcMeta))
            AddFileEntry(zip, $"{prefix}/meta.json", srcMeta);
        else if (await targetRsi.ReadEntryBytesAsync("meta.json") is { } baseMeta)
            WriteBytesEntry(zip, $"{prefix}/meta.json", baseMeta);

        foreach (var file in Directory.GetFiles(src))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("meta.json", StringComparison.OrdinalIgnoreCase)) continue;
            AddFileEntry(zip, $"{prefix}/{name}", file);
        }
    }

    private static async Task WriteWholeRsiFolderAsync(
        string destDir,
        ReplacementDef rep,
        RsiModel targetRsi,
        PackGameIndex index,
        IProgress<string>? log)
    {
        Directory.CreateDirectory(destDir);
        if (rep.Kind == ReplacementKind.WholeRsiFromGame)
        {
            var sourceRsi = GetSourceRsi(index, rep);
            log?.Report($"• {rep.TargetRsi} целиком <- {rep.SourceRsi}");
            foreach (var (fileName, bytes) in await sourceRsi.ReadAllEntriesAsync())
                await File.WriteAllBytesAsync(Path.Combine(destDir, fileName), bytes);
            return;
        }

        var src = GetSourceFolder(rep);
        log?.Report($"• {rep.TargetRsi} целиком <- {src}");
        var srcMeta = Path.Combine(src, "meta.json");
        if (File.Exists(srcMeta))
            File.Copy(srcMeta, Path.Combine(destDir, "meta.json"), true);
        else if (await targetRsi.ReadEntryBytesAsync("meta.json") is { } baseMeta)
            await File.WriteAllBytesAsync(Path.Combine(destDir, "meta.json"), baseMeta);

        foreach (var file in Directory.GetFiles(src))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("meta.json", StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(file, Path.Combine(destDir, name), true);
        }
    }

    private static async Task WriteRsiBaselineZipAsync(
        ZipArchive zip,
        RsiModel targetRsi,
        string prefix,
        HashSet<string> skipFiles)
    {
        foreach (var (name, bytes) in await targetRsi.ReadAllEntriesAsync())
        {
            if (name.Equals("meta.json", StringComparison.OrdinalIgnoreCase)) continue;
            if (skipFiles.Contains(name)) continue;
            WriteBytesEntry(zip, $"{prefix}/{name}", bytes);
        }
        if (await targetRsi.ReadEntryBytesAsync("meta.json") is { } metaBytes)
            WriteBytesEntry(zip, $"{prefix}/meta.json", metaBytes);
    }

    private static async Task WriteRsiBaselineFolderAsync(string destDir, RsiModel targetRsi)
    {
        Directory.CreateDirectory(destDir);
        foreach (var (name, bytes) in await targetRsi.ReadAllEntriesAsync())
            await File.WriteAllBytesAsync(Path.Combine(destDir, name), bytes);
    }

    private static string BuildMeta(CompileRequest request) =>
        JsonSerializer.Serialize(new
        {
            name = request.PackName,
            author = request.Author ?? "",
            version = string.IsNullOrWhiteSpace(request.Version) ? "1.0.0" : request.Version,
            description = request.Description ?? "",
            target = request.Target ?? ""
        }, new JsonSerializerOptions { WriteIndented = true });

    private static void AddFileEntry(ZipArchive zip, string entryName, string filePath)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var source = File.OpenRead(filePath);
        using var stream = entry.Open();
        source.CopyTo(stream);
    }

    private static void WriteBytesEntry(ZipArchive zip, string entryName, byte[] bytes)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string ResourcesPrefix(string folder, string rsiCanonical) =>
        $"{folder}/Resources{rsiCanonical.TrimEnd('/')}";

    private static RsiModel GetSourceRsi(PackGameIndex index, ReplacementDef rep)
    {
        if (rep.Kind is not (ReplacementKind.WholeRsiFromGame or ReplacementKind.StateFromGame))
            throw new InvalidOperationException("не игровой источник");
        if (!index.RsiByCanonical.TryGetValue(rep.SourceRsi ?? "", out var sourceRsi))
            throw new InvalidOperationException("исходный RSI не найден в индексе");
        return sourceRsi;
    }

    private static string GetSourceFolder(ReplacementDef rep) =>
        rep.SourceFolder is { Length: > 0 } dir && Directory.Exists(dir)
            ? dir
            : throw new InvalidOperationException("папка источника не найдена");

    private static RsiStateModel GetTargetState(RsiModel targetRsi, ReplacementDef rep) =>
        rep.TargetState is { Length: > 0 } name
            ? targetRsi.States.FirstOrDefault(s => s.Name == name)
              ?? throw new InvalidOperationException($"состояние «{name}» не найдено")
            : throw new InvalidOperationException("состояние не выбрано");

    private static RsiStateModel GetSourceState(RsiModel sourceRsi, ReplacementDef rep) =>
        rep.SourceState is { Length: > 0 } name
            ? sourceRsi.States.FirstOrDefault(s => s.Name == name)
              ?? throw new InvalidOperationException($"состояние «{name}» не найдено")
            : throw new InvalidOperationException("состояние источника не найдено");

    private static string StateFileFor(RsiStateModel state) =>
        string.IsNullOrEmpty(state.FileName) ? $"{state.Name}.png" : state.FileName;

    public static string SanitizeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (invalid.Contains(ch) || ch == '/' || ch == '\\') builder.Append('_');
            else builder.Append(ch);
        }
        var result = builder.ToString().Trim();
        return result.Length == 0 ? "RobusterPack" : result;
    }
}
