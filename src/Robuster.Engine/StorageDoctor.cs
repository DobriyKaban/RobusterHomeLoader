using Microsoft.Data.Sqlite;
using Robuster.Core.Paths;

namespace Robuster.Engine;

public sealed record EngineProfile(string Version, long ZipBytes, long SigBytes, DateTimeOffset LastUsed);

public sealed record ContentProfile(long VersionCount, long BlobCount, long TotalBlobBytes, long OrphanBlobCount, long OrphanBlobBytes, long DatabaseFileBytes);

public static class StorageDoctor
{
    public static bool HasContentDatabase => File.Exists(LauncherPaths.PathContentDb);

    public static ContentProfile GetContentProfile()
    {
        if (!HasContentDatabase)
            return new ContentProfile(0, 0, 0, 0, 0, 0);

        var dbBytes = new FileInfo(LauncherPaths.PathContentDb).Length;
        using var conn = new SqliteConnection($"Data Source={LauncherPaths.PathContentDb};Mode=ReadOnly;");
        conn.Open();

        long Scalar(string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
        }

        var versions = Scalar("SELECT COUNT(*) FROM ContentVersion");
        var blobs = Scalar("SELECT COUNT(*) FROM Content");
        var totalBytes = Scalar("SELECT COALESCE(SUM(Size), 0) FROM Content");
        var orphans = Scalar("SELECT COUNT(*) FROM Content WHERE Id NOT IN (SELECT ContentId FROM ContentManifest)");
        var orphanBytes = Scalar("SELECT COALESCE(SUM(Size), 0) FROM Content WHERE Id NOT IN (SELECT ContentId FROM ContentManifest)");

        return new ContentProfile(versions, blobs, totalBytes, orphans, orphanBytes, dbBytes);
    }

    public static async Task<long> CleanOrphanBlobsAsync()
    {
        if (!HasContentDatabase) return 0;

        await using var conn = new SqliteConnection($"Data Source={LauncherPaths.PathContentDb};Mode=ReadWrite;");
        await conn.OpenAsync();

        await using (var sizeCmd = conn.CreateCommand())
        {
            sizeCmd.CommandText = "SELECT COALESCE(SUM(Size), 0) FROM Content WHERE Id NOT IN (SELECT ContentId FROM ContentManifest)";
            var freed = Convert.ToInt64(await sizeCmd.ExecuteScalarAsync() ?? 0L);

            await using var deleteCmd = conn.CreateCommand();
            deleteCmd.CommandText = "DELETE FROM Content WHERE Id NOT IN (SELECT ContentId FROM ContentManifest)";
            await deleteCmd.ExecuteNonQueryAsync();
            return freed;
        }
    }

    public static void ClearContentCache()
    {
        if (File.Exists(LauncherPaths.PathContentDb)) File.Delete(LauncherPaths.PathContentDb);
        if (Directory.Exists(LauncherPaths.DirContent)) Directory.Delete(LauncherPaths.DirContent, true);
        Directory.CreateDirectory(LauncherPaths.DirContent);
    }

    public static List<EngineProfile> GetEngineProfiles()
    {
        var result = new List<EngineProfile>();
        if (!Directory.Exists(LauncherPaths.DirEngines)) return result;

        foreach (var zipPath in Directory.EnumerateFiles(LauncherPaths.DirEngines, "*.zip"))
        {
            var version = Path.GetFileNameWithoutExtension(zipPath);
            var sigPath = Path.ChangeExtension(zipPath, ".sig");
            var zipBytes = new FileInfo(zipPath).Length;
            var sigBytes = File.Exists(sigPath) ? new FileInfo(sigPath).Length : 0;
            result.Add(new EngineProfile(version, zipBytes, sigBytes, File.GetLastWriteTimeUtc(zipPath)));
        }

        return result.OrderByDescending(p => p.LastUsed).ToList();
    }

    public static void DeleteEngine(string version)
    {
        var zipPath = Path.Combine(LauncherPaths.DirEngines, version + ".zip");
        var sigPath = Path.Combine(LauncherPaths.DirEngines, version + ".sig");
        var tmpPath = Path.Combine(LauncherPaths.DirEngines, version + ".tmp");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        if (File.Exists(sigPath)) File.Delete(sigPath);
        if (File.Exists(tmpPath)) File.Delete(tmpPath);
    }

    public static void ClearAllEngines()
    {
        if (!Directory.Exists(LauncherPaths.DirEngines)) return;
        foreach (var file in Directory.EnumerateFiles(LauncherPaths.DirEngines))
            File.Delete(file);
    }
}
