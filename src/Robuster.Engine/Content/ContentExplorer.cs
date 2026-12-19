using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Robuster.Core.Paths;

namespace Robuster.Engine.Content;

public sealed record ContentVersionInfo(long Id, string DisplayTitle, string? ForkId, string? ForkVersion, DateTimeOffset LastUsed, int FileCount, long TotalSizeBytes);

public sealed record ContentFileInfo(string Path, long SizeBytes, string Compression);

public sealed record FilesPage(List<ContentFileInfo> Files, int TotalCount);

public sealed record ContentDatabaseSource(string Title, string Path, long SizeBytes);

public enum ContentDiffKind
{
    Added,
    Removed,
    Changed
}

public sealed record ContentDiffEntry(ContentDiffKind Kind, string Path, long SizeBytes);

public sealed class ContentExplorer(string dbPath)
{
    public string DbPath { get; } = dbPath;
    public bool HasDatabase => File.Exists(DbPath);

    public static List<ContentDatabaseSource> DiscoverSources()
    {
        var sources = new List<ContentDatabaseSource>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        TryAdd("Robuster Home", Path.Combine(localAppData, "RobusterHomeLoader", "content.db"));
        TryAdd("Space Station 14 (official launcher)", Path.Combine(localAppData, "Space Station 14", "launcher", "content.db"));
        TryAdd("Space Station 14 (legacy)", Path.Combine(localAppData, "SpaceStation14", "content.db"));
        TryAdd("Space Station 14 (roaming)", Path.Combine(appData, "Space Station 14", "launcher", "content.db"));

        return sources;

        void TryAdd(string title, string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                var full = Path.GetFullPath(path);
                if (!seen.Add(full)) return;
                sources.Add(new ContentDatabaseSource(title, full, new FileInfo(full).Length));
            }
            catch
            {
            }
        }
    }

    private string ConnectionString => $"Data Source={DbPath};Mode=ReadOnly;";

    public async Task<List<ContentVersionInfo>> GetVersionsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT v.Id, v.ForkId, v.ForkVersion, v.LastUsed,
                   (SELECT COUNT(*) FROM ContentManifest m WHERE m.VersionId = v.Id) AS FileCount,
                   (SELECT COALESCE(SUM(c.Size), 0) FROM ContentManifest m
                    JOIN Content c ON c.Id = m.ContentId WHERE m.VersionId = v.Id) AS TotalSize
            FROM ContentVersion v
            ORDER BY v.LastUsed DESC
            """;

        var list = new List<ContentVersionInfo>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetInt64(0);
            var forkId = reader.IsDBNull(1) ? null : reader.GetString(1);
            var forkVersion = reader.IsDBNull(2) ? null : reader.GetString(2);
            var lastUsed = DateTimeOffset.Parse(reader.GetString(3));
            var fileCount = reader.GetInt32(4);
            var totalSize = reader.GetInt64(5);
            var title = $"{forkId ?? "server"} {forkVersion}".Trim();
            if (string.IsNullOrEmpty(title)) title = $"Version {id}";
            list.Add(new ContentVersionInfo(id, title, forkId, forkVersion, lastUsed, fileCount, totalSize));
        }
        return list;
    }

    public async Task<FilesPage> GetFilesAsync(long versionId, string? search, IReadOnlyList<string>? extensions, int limit = 1000, CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        var conditions = new List<string> { "cm.VersionId = @VersionId" };
        var where = BuildWhere(versionId, search, extensions, conditions, out var addParam);

        await using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = $"SELECT COUNT(*) FROM ContentManifest cm JOIN Content c ON c.Id = cm.ContentId WHERE {where}";
            addParam(countCmd);
            var total = Convert.ToInt32(await countCmd.ExecuteScalarAsync(cancellationToken));

            await using var pageCmd = conn.CreateCommand();
            pageCmd.CommandText = $"""
                SELECT cm.Path, c.Size, c.Compression
                FROM ContentManifest cm JOIN Content c ON c.Id = cm.ContentId
                WHERE {where}
                ORDER BY cm.Path
                LIMIT @Limit
                """;
            addParam(pageCmd);
            pageCmd.Parameters.AddWithValue("@Limit", limit);

            var files = new List<ContentFileInfo>(Math.Min(total, limit));
            await using var reader = await pageCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var compression = (ContentCompressionScheme)reader.GetInt64(2) switch
                {
                    ContentCompressionScheme.Deflate => "deflate",
                    ContentCompressionScheme.ZStd => "zstd",
                    _ => "raw"
                };
                files.Add(new ContentFileInfo(reader.GetString(0), reader.GetInt64(1), compression));
            }
            return new FilesPage(files, total);
        }
    }

    private static string BuildWhere(long versionId, string? search, IReadOnlyList<string>? extensions, List<string> conditions, out Action<SqliteCommand> addParams)
    {
        var searchParam = "";
        var query = (search ?? "").Trim().Replace('\\', '/');
        if (query.Length > 0)
        {
            searchParam = $"%{query}%";
            conditions.Add("cm.Path LIKE @Search");
        }

        var extensionParams = new List<string>();
        if (extensions is { Count: > 0 })
        {
            for (var i = 0; i < extensions.Count; i++)
            {
                extensionParams.Add($"@Ext{i}");
                conditions.Add($"cm.Path LIKE @Ext{i}");
            }
        }

        addParams = cmd =>
        {
            cmd.Parameters.AddWithValue("@VersionId", versionId);
            if (searchParam.Length > 0)
                cmd.Parameters.AddWithValue("@Search", searchParam);
            for (var i = 0; i < extensionParams.Count; i++)
                cmd.Parameters.AddWithValue(extensionParams[i], $"%{extensions![i]}");
        };

        return string.Join(" AND ", conditions);
    }

    public async Task<List<string>> GetAllPathsAsync(long versionId, CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Path FROM ContentManifest WHERE VersionId = @VersionId";
        cmd.Parameters.AddWithValue("@VersionId", versionId);

        var paths = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            paths.Add(reader.GetString(0));
        return paths;
    }

    public async Task<FilesPage> GetFilesInFolderAsync(long versionId, string folderPrefix, int limit = 1000, CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        var prefix = folderPrefix ?? "";
        var conditions = prefix.Length == 0
            ? "cm.VersionId = @VersionId AND instr(cm.Path, '/') = 0"
            : "cm.VersionId = @VersionId AND substr(cm.Path, 1, @PrefixLen) = @Prefix AND instr(substr(cm.Path, @PrefixLen + 1), '/') = 0";

        await using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = $"SELECT COUNT(*) FROM ContentManifest cm JOIN Content c ON c.Id = cm.ContentId WHERE {conditions}";
            ApplyPrefixParameters(countCmd, versionId, prefix);
            var total = Convert.ToInt32(await countCmd.ExecuteScalarAsync(cancellationToken));

            await using var pageCmd = conn.CreateCommand();
            pageCmd.CommandText = $"""
                SELECT cm.Path, c.Size, c.Compression
                FROM ContentManifest cm JOIN Content c ON c.Id = cm.ContentId
                WHERE {conditions}
                ORDER BY cm.Path
                LIMIT @Limit
                """;
            ApplyPrefixParameters(pageCmd, versionId, prefix);
            pageCmd.Parameters.AddWithValue("@Limit", limit);

            var files = new List<ContentFileInfo>(Math.Min(total, limit));
            await using var reader = await pageCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var compression = (ContentCompressionScheme)reader.GetInt64(2) switch
                {
                    ContentCompressionScheme.Deflate => "deflate",
                    ContentCompressionScheme.ZStd => "zstd",
                    _ => "raw"
                };
                files.Add(new ContentFileInfo(reader.GetString(0), reader.GetInt64(1), compression));
            }
            return new FilesPage(files, total);
        }
    }

    private static void ApplyPrefixParameters(SqliteCommand cmd, long versionId, string prefix)
    {
        cmd.Parameters.AddWithValue("@VersionId", versionId);
        if (prefix.Length > 0)
        {
            cmd.Parameters.AddWithValue("@PrefixLen", prefix.Length);
            cmd.Parameters.AddWithValue("@Prefix", prefix);
        }
    }

    public async Task<List<ContentDiffEntry>> GetDiffAsync(long versionA, long versionB, CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(a.Path, b.Path) AS Path,
                CASE
                    WHEN a.Path IS NULL THEN 1
                    WHEN b.Path IS NULL THEN 2
                    WHEN a.Hash = b.Hash THEN 0
                    ELSE 3
                END AS Kind,
                COALESCE(cA.Size, cB.Size) AS Size
            FROM
                (SELECT cm.Path, c.Hash FROM ContentManifest cm JOIN Content c ON c.Id = cm.ContentId WHERE cm.VersionId = @A) a
                FULL JOIN
                (SELECT cm.Path, c.Hash FROM ContentManifest cm JOIN Content c ON c.Id = cm.ContentId WHERE cm.VersionId = @B) b
                ON a.Path = b.Path
                LEFT JOIN Content cA ON cA.Hash = a.Hash
                LEFT JOIN Content cB ON cB.Hash = b.Hash
            WHERE a.Path IS NULL OR b.Path IS NULL OR a.Hash != b.Hash
            ORDER BY Path
            LIMIT 5000
            """;
        cmd.Parameters.AddWithValue("@A", versionA);
        cmd.Parameters.AddWithValue("@B", versionB);

        var entries = new List<ContentDiffEntry>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var kind = reader.GetInt64(1) switch
            {
                1 => ContentDiffKind.Added,
                2 => ContentDiffKind.Removed,
                _ => ContentDiffKind.Changed
            };
            entries.Add(new ContentDiffEntry(kind, reader.GetString(0), reader.IsDBNull(2) ? 0 : reader.GetInt64(2)));
        }
        return entries;
    }

    public async Task<byte[]> ReadFileAsync(long versionId, string path, CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.Data, c.Compression FROM ContentManifest cm
            JOIN Content c ON c.Id = cm.ContentId
            WHERE cm.VersionId = @VersionId AND cm.Path = @Path LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@VersionId", versionId);
        cmd.Parameters.AddWithValue("@Path", path);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new FileNotFoundException($"File '{path}' not found in content version {versionId}.");

        var data = (byte[])reader[0];
        var compression = (ContentCompressionScheme)reader.GetInt64(1);
        return compression switch
        {
            ContentCompressionScheme.None => data,
            ContentCompressionScheme.Deflate => Inflate(data),
            ContentCompressionScheme.ZStd => await InflateZstdAsync(data),
            _ => throw new InvalidDataException($"Unknown compression scheme: {compression}")
        };
    }

    public async Task ExportVersionAsync(long versionId, string targetDirectory, IProgress<int>? progress, CancellationToken cancellationToken = default)
    {
        var page = await GetFilesAsync(versionId, null, null, int.MaxValue, cancellationToken);
        var files = page.Files;
        Directory.CreateDirectory(targetDirectory);

        var done = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = await ReadFileAsync(versionId, file.Path, cancellationToken);
            var targetPath = Path.Combine(targetDirectory, file.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            await File.WriteAllBytesAsync(targetPath, data, cancellationToken);

            done++;
            if (progress != null && (done % 25 == 0 || done == files.Count))
                progress.Report((int)(done * 100.0 / files.Count));
        }
    }

    public async Task ReadMatchingFilesAsync(
        long versionId,
        Func<string, bool> predicate,
        Action<string, byte[]> onFile,
        CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT cm.Path, c.Data, c.Compression
            FROM ContentManifest cm
            JOIN Content c ON c.Id = cm.ContentId
            WHERE cm.VersionId = @VersionId
              AND (cm.Path LIKE '%.rsic'
                   OR cm.Path LIKE '%meta.json'
                   OR cm.Path LIKE 'Prototypes/%.yml'
                   OR cm.Path LIKE 'Resources/Prototypes/%.yml')
            """;
        cmd.Parameters.AddWithValue("@VersionId", versionId);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = reader.GetString(0);
            if (!predicate(path)) continue;

            var raw = (byte[])reader[1];
            var compression = (ContentCompressionScheme)reader.GetInt64(2);
            var decompressed = compression switch
            {
                ContentCompressionScheme.None => raw,
                ContentCompressionScheme.Deflate => Inflate(raw),
                ContentCompressionScheme.ZStd => InflateZstd(raw),
                _ => throw new InvalidDataException($"Unknown compression scheme: {compression}")
            };
            onFile(path, decompressed);
        }
    }

    private static byte[] Inflate(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        deflate.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] InflateZstd(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var zstd = new ZStdDecompressStream(input);
        using var output = new MemoryStream();
        zstd.CopyTo(output);
        return output.ToArray();
    }

    private static async Task<byte[]> InflateZstdAsync(byte[] data)
    {
        using var input = new MemoryStream(data);
        await using var zstd = new ZStdDecompressStream(input);
        using var output = new MemoryStream();
        await zstd.CopyToAsync(output);
        return output.ToArray();
    }
}
