using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SkiaSharp;

namespace Robuster.App.PackBuilder;

public static class PackRsicCodec
{
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private const string RsicMetaKeyword = "robusttoolbox_rsic_meta";

    public static byte[]? ExtractMetaJsonBytes(byte[] pngBytes)
    {
        if (pngBytes.Length < 8 || !pngBytes.AsSpan(0, 8).SequenceEqual(PngSignature))
            return null;

        var pos = 8;
        while (pos + 12 <= pngBytes.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(pos, 4));
            if (length < 0 || pos + 12L + length > pngBytes.Length)
                break;

            var type = Encoding.ASCII.GetString(pngBytes, pos + 4, 4);
            var data = pngBytes.AsSpan(pos + 8, length);

            if (type == "tEXt")
            {
                var nul = data.IndexOf((byte)0);
                if (nul > 0 && Encoding.ASCII.GetString(data[..nul]) == RsicMetaKeyword)
                    return data[(nul + 1)..].ToArray();
            }
            else if (type == "zTXt")
            {
                var nul = data.IndexOf((byte)0);
                if (nul > 0 && nul + 2 <= data.Length && Encoding.ASCII.GetString(data[..nul]) == RsicMetaKeyword)
                    return InflateZlib(data[(nul + 2)..]);
            }
            else if (type == "iTXt")
            {
                var nul = data.IndexOf((byte)0);
                if (nul > 0 && nul + 3 <= data.Length && Encoding.ASCII.GetString(data[..nul]) == RsicMetaKeyword)
                {
                    var compressed = data[nul + 1] == 1;
                    var cursor = nul + 3;
                    var langEnd = data[cursor..].IndexOf((byte)0);
                    if (langEnd >= 0)
                    {
                        cursor += langEnd + 1;
                        var transEnd = data[cursor..].IndexOf((byte)0);
                        if (transEnd >= 0)
                        {
                            var textSpan = data[(cursor + transEnd + 1)..];
                            return compressed ? InflateZlib(textSpan) : textSpan.ToArray();
                        }
                    }
                }
            }
            else if (type == "IEND")
            {
                break;
            }

            pos += 12 + length;
        }

        return null;
    }

    public static byte[]? ExtractStateCellPng(
        SKBitmap atlas,
        RsiModel rsi,
        RsiStateModel state,
        int frame,
        int direction,
        int? maxSize = null)
    {
        var w = Math.Max(1, rsi.Width);
        var h = Math.Max(1, rsi.Height);
        var sheetCols = Math.Max(1, atlas.Width / w);

        var (cellOffset, ok) = ResolveCellOffset(state, direction, frame);
        if (!ok) return null;

        var cellIdx = state.BaseCellIndex + cellOffset;
        var sx = (cellIdx % sheetCols) * w;
        var sy = (cellIdx / sheetCols) * h;
        if (sx + w > atlas.Width || sy + h > atlas.Height)
            return null;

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
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };
        canvas.DrawBitmap(atlas, SKRect.Create(sx, sy, w, h), SKRect.Create(0, 0, dstW, dstH), paint);

        using var image = SKImage.FromBitmap(target);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    public static byte[]? ExtractStateStripPng(SKBitmap atlas, RsiModel rsi, RsiStateModel state)
    {
        var w = Math.Max(1, rsi.Width);
        var h = Math.Max(1, rsi.Height);
        var cols = Math.Max(1, state.Frames);
        var rows = Math.Max(1, state.Directions);
        var sheetCols = Math.Max(1, atlas.Width / w);

        using var strip = new SKBitmap(w * cols, h * rows, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var canvas = new SKCanvas(strip);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false };

        for (var dir = 0; dir < rows; dir++)
        {
            for (var frm = 0; frm < cols; frm++)
            {
                var (cellOffset, ok) = ResolveCellOffset(state, dir, frm);
                if (!ok) continue;

                var cellIdx = state.BaseCellIndex + cellOffset;
                var sx = (cellIdx % sheetCols) * w;
                var sy = (cellIdx / sheetCols) * h;
                if (sx + w > atlas.Width || sy + h > atlas.Height) continue;

                canvas.DrawBitmap(atlas, SKRect.Create(sx, sy, w, h), SKRect.Create(frm * w, dir * h, w, h), paint);
            }
        }

        using var image = SKImage.FromBitmap(strip);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static (int Offset, bool Found) ResolveCellOffset(RsiStateModel state, int direction, int frame)
    {
        var dirs = Math.Max(1, state.Directions);
        var dir = Math.Clamp(direction, 0, dirs - 1);

        if (state.DirectionFrameCounts is { Count: > 0 } counts && dir < counts.Count)
        {
            var baseDirOffset = 0;
            for (var i = 0; i < dir; i++)
                baseDirOffset += Math.Max(1, counts[i]);
            var dirFrames = Math.Max(1, counts[dir]);
            var f = Math.Clamp(frame, 0, dirFrames - 1);
            return (baseDirOffset + f, true);
        }

        var totalFrames = Math.Max(1, state.Frames);
        return (dir * totalFrames + Math.Clamp(frame, 0, totalFrames - 1), true);
    }

    private static byte[] InflateZlib(ReadOnlySpan<byte> zlibData)
    {
        using var input = new MemoryStream(zlibData.ToArray());
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }
}

