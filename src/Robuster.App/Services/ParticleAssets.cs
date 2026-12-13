using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Robuster.Core.Paths;

namespace Robuster.App.Services;

public readonly record struct ParticleImageAddResult(string Path, bool Cropped);

public static class ParticleAssets
{
    public static readonly string[] SupportedExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];
    private const int ProcessedSize = 128;

    public static string DirectoryPath => Path.Combine(LauncherPaths.DirUserData, "particles");

    public static event Action? Changed;

    public static IReadOnlyList<string> GetImages() => GetImages(DirectoryPath);

    public static IReadOnlyList<string> GetImages(string directory)
    {
        if (!Directory.Exists(directory)) return [];
        return Directory.EnumerateFiles(directory, "*.png")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Copies a user image into the particle folder and automatically crops it to a
    /// centre square, then masks it into a circle with a transparent background.
    /// Falls back to saving the original image as PNG if circle cropping fails.
    /// </summary>
    public static ParticleImageAddResult AddImage(string sourcePath, string? directory = null)
    {
        var destination = ReserveDestination(sourcePath, directory);
        SaveOriginal(sourcePath, destination);

        try
        {
            CropToCircle(sourcePath, destination);
            return new ParticleImageAddResult(destination, true);
        }
        catch (Exception cropException)
        {
            TryDelete(destination);
            try
            {
                CopyAsPng(sourcePath, destination);
                return new ParticleImageAddResult(destination, false);
            }
            catch
            {
                TryDelete(destination);
                throw new InvalidOperationException(
                    $"Не удалось обработать картинку: {cropException.Message}", cropException);
            }
        }
    }

    /// <summary>
    /// Adds an image cropped to a circle using a user-selected square in source pixels.
    /// </summary>
    public static string AddImageWithCrop(string sourcePath, Rect pixelRect, string? directory = null)
    {
        var destination = ReserveDestination(sourcePath, directory);
        using (var source = new Bitmap(sourcePath))
            RenderCircle(source, pixelRect, destination);
        SaveOriginal(sourcePath, destination);
        return destination;
    }

    /// <summary>
    /// Re-crops an existing particle image using a user-selected square in source pixels.
    /// </summary>
    public static void SaveCrop(string processedPath, string sourcePath, Rect pixelRect)
    {
        using var source = new Bitmap(sourcePath);
        RenderCircle(source, pixelRect, processedPath);
    }

    /// <summary>
    /// Returns the untouched original for re-cropping when it was kept, otherwise the stored PNG.
    /// </summary>
    public static string GetSourceForCrop(string processedPath)
    {
        var directory = Path.GetDirectoryName(processedPath);
        if (directory != null)
        {
            var baseName = Path.GetFileNameWithoutExtension(processedPath);
            foreach (var extension in SupportedExtensions)
            {
                var candidate = Path.Combine(directory, "originals", baseName + extension);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return processedPath;
    }

    private static string ReserveDestination(string sourcePath, string? directory)
    {
        directory ??= DirectoryPath;
        Directory.CreateDirectory(directory);

        var extension = Path.GetExtension(sourcePath);
        if (!SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Поддерживаются PNG, JPG, WEBP и BMP.");

        var baseName = SanitizeFileName(Path.GetFileNameWithoutExtension(sourcePath));
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "particle";

        var destination = Path.Combine(directory, baseName + ".png");
        var counter = 1;
        while (File.Exists(destination))
        {
            destination = Path.Combine(directory, $"{baseName}-{counter}.png");
            counter++;
        }
        return destination;
    }

    private static void SaveOriginal(string sourcePath, string processedDestination)
    {
        try
        {
            var directory = Path.GetDirectoryName(processedDestination);
            if (directory == null) return;
            var originals = Path.Combine(directory, "originals");
            Directory.CreateDirectory(originals);
            var name = Path.GetFileNameWithoutExtension(processedDestination) + Path.GetExtension(sourcePath);
            File.Copy(sourcePath, Path.Combine(originals, name), true);
        }
        catch
        {
            // Originals are best-effort; manual cropping falls back to the stored PNG.
        }
    }

    private static void CropToCircle(string sourcePath, string destination)
    {
        using var source = new Bitmap(sourcePath);
        var width = source.PixelSize.Width;
        var height = source.PixelSize.Height;
        var side = Math.Min(width, height);
        if (side <= 0)
            throw new InvalidOperationException("Изображение пустое или повреждено.");

        var rect = new Rect((width - side) / 2.0, (height - side) / 2.0, side, side);
        RenderCircle(source, rect, destination);
    }

    private static void RenderCircle(Bitmap source, Rect pixelRect, string destination)
    {
        if (source.PixelSize.Width <= 0 || source.PixelSize.Height <= 0)
            throw new InvalidOperationException("Изображение пустое или повреждено.");

        var scale = source.Size.Width / source.PixelSize.Width;
        var sourceRect = new Rect(
            pixelRect.X * scale, pixelRect.Y * scale,
            pixelRect.Width * scale, pixelRect.Height * scale);

        using var target = new RenderTargetBitmap(
            new PixelSize(ProcessedSize, ProcessedSize), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
        {
            var circle = new EllipseGeometry(new Rect(0, 0, ProcessedSize, ProcessedSize));
            using (context.PushGeometryClip(circle))
            {
                context.DrawImage(source, sourceRect, new Rect(0, 0, ProcessedSize, ProcessedSize));
            }
        }

        target.Save(destination);
    }

    private static void CopyAsPng(string sourcePath, string destination)
    {
        using var source = new Bitmap(sourcePath);
        source.Save(destination);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(ch => Array.IndexOf(invalid, ch) >= 0 ? '_' : ch).ToArray();
        return new string(chars).Trim().TrimEnd('.');
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    public static void RemoveImage(string path)
    {
        TryDelete(path);
        var directory = Path.GetDirectoryName(path);
        if (directory == null) return;
        var baseName = Path.GetFileNameWithoutExtension(path);
        foreach (var extension in SupportedExtensions)
            TryDelete(Path.Combine(directory, "originals", baseName + extension));
    }

    public static void Clear(string? directory = null)
    {
        directory ??= DirectoryPath;
        if (!Directory.Exists(directory)) return;
        foreach (var image in GetImages(directory))
            RemoveImage(image);
        try { Directory.Delete(Path.Combine(directory, "originals"), true); }
        catch { }
    }

    public static void NotifyChanged() => Changed?.Invoke();
}