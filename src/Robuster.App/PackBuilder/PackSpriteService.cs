using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using Robuster.Core.Paths;
using SkiaSharp;

namespace Robuster.App.PackBuilder;

public static class PackSpriteService
{
    private static readonly SemaphoreSlim DecodeGate = new(4, 4);
    private static readonly ConcurrentDictionary<string, byte[]> RsicRawCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentQueue<string> RsicCacheOrder = new();
    private const int MaxRsicCacheEntries = 32;

    private static string ThumbsDir => Path.Combine(LauncherPaths.DirLocalData, "packbuilder-thumbs");

    public static string ThumbPath(string key, int size)
    {
        var hash = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return Path.Combine(ThumbsDir, $"{hash}_{size}.png");
    }

    private static byte[]? GetRsicBytesCached(RsiModel rsi, string sourceKey)
    {
        var cacheKey = $"{sourceKey}|{rsi.CanonicalPath}";
        if (RsicRawCache.TryGetValue(cacheKey, out var hit))
            return hit;

        var raw = rsi.ReadRsicBytesSync();
        if (raw == null || raw.Length == 0) return null;

        if (RsicRawCache.TryAdd(cacheKey, raw))
        {
            RsicCacheOrder.Enqueue(cacheKey);
            while (RsicRawCache.Count > MaxRsicCacheEntries && RsicCacheOrder.TryDequeue(out var oldest))
                RsicRawCache.TryRemove(oldest, out _);
        }

        return raw;
    }

    public static byte[]? LoadStatePng(RsiModel rsi, RsiStateModel state, int frame, int direction, int? maxSize = null, string sourceKey = "")
    {
        try
        {
            if (rsi.IsCompiledRsic)
            {
                var rsicBytes = string.IsNullOrEmpty(sourceKey) ? rsi.ReadRsicBytesSync() : GetRsicBytesCached(rsi, sourceKey);
                if (rsicBytes == null || rsicBytes.Length == 0) return null;
                using var atlas = SKBitmap.Decode(rsicBytes);
                return atlas == null ? null : PackRsicCodec.ExtractStateCellPng(atlas, rsi, state, frame, direction, maxSize);
            }

            var rawBytes = rsi.ReadEntryBytesSync(state.FileName);
            if (rawBytes == null || rawBytes.Length == 0) return null;

            using var src = SKBitmap.Decode(rawBytes);
            if (src == null) return null;

            var cols = Math.Max(1, state.Frames);
            var rows = Math.Max(1, state.Directions);
            var w = Math.Max(1, src.Width / cols);
            var h = Math.Max(1, src.Height / rows);

            var fx = Math.Clamp(frame, 0, cols - 1);
            var fy = Math.Clamp(direction, 0, rows - 1);

            var dstW = w;
            var dstH = h;
            if (maxSize.HasValue)
            {
                var scale = Math.Min((double)maxSize.Value / w, (double)maxSize.Value / h);
                if (scale < 1 && !double.IsNaN(scale) && !double.IsInfinity(scale))
                {
                    dstW = Math.Max(1, (int)Math.Round(w * scale));
                    dstH = Math.Max(1, (int)Math.Round(h * scale));
                }
            }

            using var target = new SKBitmap(dstW, dstH, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var canvas = new SKCanvas(target);
            canvas.Clear(SKColors.Transparent);
            var srcRect = SKRect.Create(fx * w, fy * h, w, h);
            var dstRect = SKRect.Create(0, 0, dstW, dstH);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
            canvas.DrawBitmap(src, srcRect, dstRect, paint);

            using var image = SKImage.FromBitmap(target);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public static Bitmap? LoadStateBitmap(RsiModel rsi, RsiStateModel state, int frame = 0, int direction = 0, int? maxSize = null)
    {
        var bytes = LoadStatePng(rsi, state, frame, direction, maxSize);
        if (bytes == null) return null;
        using var ms = new MemoryStream(bytes);
        try { return new Bitmap(ms); } catch { return null; }
    }

    public static Bitmap? LoadFullStripBitmap(RsiModel rsi, RsiStateModel state, string sourceKey = "")
    {
        try
        {
            byte[]? bytes;
            if (rsi.IsCompiledRsic)
            {
                var rsicBytes = string.IsNullOrEmpty(sourceKey) ? rsi.ReadRsicBytesSync() : GetRsicBytesCached(rsi, sourceKey);
                if (rsicBytes == null || rsicBytes.Length == 0) return null;
                using var atlas = SKBitmap.Decode(rsicBytes);
                bytes = atlas == null ? null : PackRsicCodec.ExtractStateStripPng(atlas, rsi, state);
            }
            else
            {
                bytes = rsi.ReadEntryBytesSync(state.FileName);
            }

            if (bytes == null || bytes.Length == 0) return null;
            using var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }

    public static byte[]? LoadStateTilePng(RsiModel rsi, RsiStateModel state, int maxSize, string sourceKey = "")
    {
        if (state.Directions <= 1)
            return LoadStatePng(rsi, state, 0, 0, maxSize, sourceKey);

        try
        {
            var dirs = Math.Max(1, state.Directions);
            var w = Math.Max(1, rsi.Width);
            var h = Math.Max(1, rsi.Height);
            var gridCols = dirs <= 4 ? 2 : 4;
            var gridRows = (dirs + gridCols - 1) / gridCols;
            var targetSize = Math.Max(32, maxSize);
            const int gap = 2;
            var cellW = Math.Max(8, (targetSize - (gridCols - 1) * gap) / gridCols);
            var cellH = Math.Max(8, (targetSize - (gridRows - 1) * gap) / gridRows);

            byte[]? stripBytes;
            if (rsi.IsCompiledRsic)
            {
                var rsicBytes = string.IsNullOrEmpty(sourceKey) ? rsi.ReadRsicBytesSync() : GetRsicBytesCached(rsi, sourceKey);
                if (rsicBytes == null || rsicBytes.Length == 0) return null;
                using var atlas = SKBitmap.Decode(rsicBytes);
                stripBytes = atlas == null ? null : PackRsicCodec.ExtractStateStripPng(atlas, rsi, state);
            }
            else
            {
                stripBytes = rsi.ReadEntryBytesSync(state.FileName);
            }

            if (stripBytes == null || stripBytes.Length == 0) return null;
            using var strip = SKBitmap.Decode(stripBytes);
            if (strip == null) return null;

            var cols = Math.Max(1, state.Frames);
            var srcW = Math.Max(1, strip.Width / cols);
            var srcH = Math.Max(1, strip.Height / dirs);

            var outW = gridCols * cellW + (gridCols - 1) * gap;
            var outH = gridRows * cellH + (gridRows - 1) * gap;
            using var target = new SKBitmap(outW, outH, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var canvas = new SKCanvas(target);
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };

            for (var d = 0; d < dirs; d++)
            {
                var gx = d % gridCols;
                var gy = d / gridCols;
                var scale = Math.Min((double)cellW / srcW, (double)cellH / srcH);
                var dw = (float)(srcW * scale);
                var dh = (float)(srcH * scale);
                var dx = gx * (cellW + gap) + (cellW - dw) / 2f;
                var dy = gy * (cellH + gap) + (cellH - dh) / 2f;
                var srcRect = SKRect.Create(0, d * srcH, srcW, srcH);
                var dstRect = SKRect.Create(dx, dy, dw, dh);
                canvas.DrawBitmap(strip, srcRect, dstRect, paint);
            }

            using var image = SKImage.FromBitmap(target);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        catch
        {
            return LoadStatePng(rsi, state, 0, 0, maxSize, sourceKey);
        }
    }

    public static async Task<byte[]?> GetStatePngCachedAsync(
        RsiModel rsi,
        RsiStateModel state,
        int maxSize,
        string sourceKey,
        bool includeAllDirections = false,
        int direction = 0)
    {
        try
        {
            var clampedDir = Math.Clamp(direction, 0, Math.Max(0, state.Directions - 1));
            var suffix = includeAllDirections && state.Directions > 1 ? "tile" : $"f0d{clampedDir}";
            var path = ThumbPath($"{sourceKey}|{rsi.CanonicalPath}#{state.Name}#{state.BaseCellIndex}#{suffix}", maxSize);
            if (File.Exists(path))
                return await File.ReadAllBytesAsync(path);

            await DecodeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (File.Exists(path))
                    return await File.ReadAllBytesAsync(path);

                var bytes = await Task.Run(() => includeAllDirections && state.Directions > 1
                    ? LoadStateTilePng(rsi, state, maxSize, sourceKey)
                    : LoadStatePng(rsi, state, 0, clampedDir, maxSize, sourceKey));
                if (bytes == null) return null;

                Directory.CreateDirectory(ThumbsDir);
                try { await File.WriteAllBytesAsync(path, bytes); } catch { }
                return bytes;
            }
            finally
            {
                DecodeGate.Release();
            }
        }
        catch
        {
            return null;
        }
    }

    public static Bitmap? LoadScaledPreview(string pngPath, int size)
    {
        try
        {
            var bytes = File.ReadAllBytes(pngPath);
            using var src = SKBitmap.Decode(bytes);
            if (src == null) return null;
            using var target = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var canvas = new SKCanvas(target);
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
            canvas.DrawBitmap(src, SKRect.Create(0, 0, src.Width, src.Height), SKRect.Create(0, 0, size, size), paint);
            using var image = SKImage.FromBitmap(target);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var ms = new MemoryStream(data.ToArray());
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }
}
