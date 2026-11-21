using Robuster.Core.Paths;

namespace Robuster.App.Services;

public static class ParticleAssets
{
    public static readonly string[] SupportedExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    public static string DirectoryPath => Path.Combine(LauncherPaths.DirUserData, "particles");

    public static event Action? Changed;

    public static IReadOnlyList<string> GetImages() => GetImages(DirectoryPath);

    public static IReadOnlyList<string> GetImages(string directory)
    {
        if (!Directory.Exists(directory)) return [];
        return Directory.EnumerateFiles(directory)
            .Where(path => SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string AddImage(string sourcePath, string? directory = null)
    {
        directory ??= DirectoryPath;
        Directory.CreateDirectory(directory);

        var extension = Path.GetExtension(sourcePath);
        if (!SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Поддерживаются PNG, JPG, WEBP и BMP.");

        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var destination = Path.Combine(directory, Path.GetFileName(sourcePath));
        var counter = 1;
        while (File.Exists(destination))
        {
            destination = Path.Combine(directory, $"{baseName}-{counter}{extension}");
            counter++;
        }

        File.Copy(sourcePath, destination);
        return destination;
    }

    public static void Clear(string? directory = null)
    {
        directory ??= DirectoryPath;
        if (!Directory.Exists(directory)) return;
        foreach (var image in GetImages(directory))
        {
            try { File.Delete(image); }
            catch { }
        }
    }

    public static void NotifyChanged() => Changed?.Invoke();
}