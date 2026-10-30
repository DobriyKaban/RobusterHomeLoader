using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Robuster.Core.Paths;
using Serilog;

namespace Robuster.Engine.Content;

public sealed class ContentDatabase(string? connectionString = null)
{
    private readonly string _connectionString = connectionString ?? $"Data Source={LauncherPaths.PathContentDb};Mode=ReadWriteCreate;";
    private readonly ILogger _logger = Log.ForContext<ContentDatabase>();
    private bool _initialized;

    public async Task InitializeAsync()
    {
        if (_initialized) return;

        LauncherPaths.EnsureDirectories();

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;

            CREATE TABLE IF NOT EXISTS ContentVersion (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Hash BLOB NOT NULL,
                ForkId TEXT NULL,
                ForkVersion TEXT NULL,
                LastUsed TEXT NOT NULL,
                ZipHash BLOB NULL
            );

            CREATE TABLE IF NOT EXISTS Content (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Hash BLOB NOT NULL UNIQUE,
                Size INTEGER NOT NULL,
                Compression INTEGER NOT NULL,
                Data BLOB NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ContentManifest (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                VersionId INTEGER NOT NULL REFERENCES ContentVersion(Id) ON DELETE CASCADE,
                Path TEXT NOT NULL,
                ContentId INTEGER NOT NULL REFERENCES Content(Id) ON DELETE RESTRICT
            );

            CREATE TABLE IF NOT EXISTS ContentEngineDependency (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                VersionId INTEGER NOT NULL REFERENCES ContentVersion(Id) ON DELETE CASCADE,
                ModuleName TEXT NOT NULL,
                ModuleVersion TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS RunningClient (
                ProcessId INTEGER PRIMARY KEY,
                MainModule TEXT NOT NULL,
                UsedVersion INTEGER NOT NULL REFERENCES ContentVersion(Id) ON DELETE RESTRICT
            );

            CREATE UNIQUE INDEX IF NOT EXISTS ContentManifestUniqueIndex ON ContentManifest(VersionId, Path);
            CREATE UNIQUE INDEX IF NOT EXISTS ContentEngineModuleUniqueIndex ON ContentEngineDependency(VersionId, ModuleName);
            """;
        await cmd.ExecuteNonQueryAsync();

        _initialized = true;
        _logger.Information("Content database initialized at {Path}", LauncherPaths.PathContentDb);
    }

    private static async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var conn = new SqliteConnection($"Data Source={LauncherPaths.PathContentDb};Mode=ReadWrite;");
        await conn.OpenAsync(cancellationToken);
        return conn;
    }

    public Task<long?> TryGetExistingVersionByHashAsync(byte[] hash, CancellationToken cancellationToken = default) =>
        FindExistingVersionAsync("Hash", hash, cancellationToken);

    public Task<long?> TryGetExistingVersionByZipHashAsync(byte[] zipHash, CancellationToken cancellationToken = default) =>
        FindExistingVersionAsync("ZipHash", zipHash, cancellationToken);

    private static async Task<long?> FindExistingVersionAsync(string column, byte[] value, CancellationToken cancellationToken)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);

        await using var findCmd = conn.CreateCommand();
        findCmd.CommandText = $"SELECT Id FROM ContentVersion WHERE {column} = @Value LIMIT 1;";
        findCmd.Parameters.AddWithValue("@Value", value);
        var existing = await findCmd.ExecuteScalarAsync(cancellationToken);
        if (existing == null) return null;

        var versionId = (long)existing;
        await using var touchCmd = conn.CreateCommand();
        touchCmd.CommandText = "UPDATE ContentVersion SET LastUsed = @LastUsed WHERE Id = @Id;";
        touchCmd.Parameters.AddWithValue("@LastUsed", DateTimeOffset.UtcNow.ToString("O"));
        touchCmd.Parameters.AddWithValue("@Id", versionId);
        await touchCmd.ExecuteNonQueryAsync(cancellationToken);

        return versionId;
    }

    public async Task<List<int>> GetMissingBlobIndicesAsync(
        IReadOnlyList<(byte[] Hash, string Path)> entries,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);

        var toDownload = new List<int>();
        var queuedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using var checkBlobCmd = conn.CreateCommand();
        checkBlobCmd.CommandText = "SELECT 1 FROM Content WHERE Hash = @Hash LIMIT 1;";
        var pHash = checkBlobCmd.Parameters.Add("@Hash", SqliteType.Blob);

        for (var i = 0; i < entries.Count; i++)
        {
            if (!queuedHashes.Add(Convert.ToHexString(entries[i].Hash))) continue;

            pHash.Value = entries[i].Hash;
            if (await checkBlobCmd.ExecuteScalarAsync(cancellationToken) == null)
                toDownload.Add(i);
        }

        return toDownload;
    }

    public async Task IngestBlobStreamAsync(
        Stream stream,
        IReadOnlyList<int> toDownload,
        IReadOnlyList<(byte[] Hash, string Path)> entries,
        IProgress<float>? progress,
        CancellationToken cancellationToken = default)
    {
        var streamHeader = new byte[4];
        await stream.ReadExactlyAsync(streamHeader, cancellationToken);
        var preCompressed = (BinaryPrimitives.ReadInt32LittleEndian(streamHeader) & 1) != 0;
        var headerBuf = new byte[preCompressed ? 8 : 4];

        await using var conn = await OpenConnectionAsync(cancellationToken);

        await using var tx = conn.BeginTransaction();
        await using var insertCmd = conn.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText = """
            INSERT INTO Content (Hash, Size, Compression, Data)
            VALUES (@Hash, @Size, @Compression, @Data)
            ON CONFLICT(Hash) DO NOTHING;
            """;
        var pInsertHash = insertCmd.Parameters.Add("@Hash", SqliteType.Blob);
        var pInsertSize = insertCmd.Parameters.Add("@Size", SqliteType.Integer);
        var pInsertCompr = insertCmd.Parameters.Add("@Compression", SqliteType.Integer);
        var pInsertData = insertCmd.Parameters.Add("@Data", SqliteType.Blob);

        for (var i = 0; i < toDownload.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await stream.ReadExactlyAsync(headerBuf, cancellationToken);
            var uncompressedLen = BinaryPrimitives.ReadInt32LittleEndian(headerBuf.AsSpan(0, 4));

            var manifestEntry = entries[toDownload[i]];
            byte compression;
            byte[] data;

            if (preCompressed)
            {
                var compressedLen = BinaryPrimitives.ReadInt32LittleEndian(headerBuf.AsSpan(4, 4));
                if (compressedLen > 0)
                {
                    data = new byte[compressedLen];
                    compression = (byte)ContentCompressionScheme.ZStd;
                }
                else
                {
                    data = new byte[uncompressedLen];
                    compression = (byte)ContentCompressionScheme.None;
                }
            }
            else
            {
                data = new byte[uncompressedLen];
                compression = (byte)ContentCompressionScheme.None;
            }
            await stream.ReadExactlyAsync(data, cancellationToken);

            pInsertHash.Value = manifestEntry.Hash;
            pInsertSize.Value = uncompressedLen;
            pInsertCompr.Value = compression;
            pInsertData.Value = data;

            await insertCmd.ExecuteNonQueryAsync(cancellationToken);

            if (progress != null && (i % 25 == 0 || i == toDownload.Count - 1))
                progress.Report((float)(i + 1) / toDownload.Count);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task<long> IngestManifestVersionAsync(
        byte[] manifestHashBytes,
        string? forkId,
        string? forkVersion,
        string engineVersion,
        IReadOnlyList<(byte[] Hash, string Path)> entries,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var tx = conn.BeginTransaction();

        var versionId = await InsertVersionAsync(conn, tx, manifestHashBytes, null, forkId, forkVersion, engineVersion, cancellationToken);
        await InsertEngineDependencyAsync(conn, tx, versionId, engineVersion, cancellationToken);

        await using var linkCmd = conn.CreateCommand();
        linkCmd.Transaction = tx;
        linkCmd.CommandText = """
            INSERT INTO ContentManifest (VersionId, Path, ContentId)
            VALUES (@VersionId, @Path, (SELECT Id FROM Content WHERE Hash = @Hash LIMIT 1))
            ON CONFLICT(VersionId, Path) DO NOTHING;
            """;
        linkCmd.Parameters.AddWithValue("@VersionId", versionId);
        var pLinkPath = linkCmd.Parameters.Add("@Path", SqliteType.Text);
        var pLinkHash = linkCmd.Parameters.Add("@Hash", SqliteType.Blob);

        foreach (var (hash, path) in entries)
        {
            pLinkPath.Value = NormalizePath(path);
            pLinkHash.Value = hash;
            await linkCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        return versionId;
    }

    public async Task<long> IngestZipArchiveAsync(
        byte[] zipBytes,
        byte[] zipHash,
        string? forkId,
        string? forkVersion,
        string engineVersion,
        CancellationToken cancellationToken = default)
    {
        using var archive = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);

        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var tx = conn.BeginTransaction();

        var versionId = await InsertVersionAsync(conn, tx, zipHash, zipHash, forkId, forkVersion, engineVersion, cancellationToken);
        await InsertEngineDependencyAsync(conn, tx, versionId, engineVersion, cancellationToken);

        await using var blobCmd = conn.CreateCommand();
        blobCmd.Transaction = tx;
        blobCmd.CommandText = """
            INSERT INTO Content (Hash, Size, Compression, Data)
            VALUES (@Hash, @Size, @Compression, @Data)
            ON CONFLICT(Hash) DO NOTHING;
            SELECT Id FROM Content WHERE Hash = @Hash LIMIT 1;
            """;
        var pBlobHash = blobCmd.Parameters.Add("@Hash", SqliteType.Blob);
        var pBlobSize = blobCmd.Parameters.Add("@Size", SqliteType.Integer);
        var pBlobCompr = blobCmd.Parameters.Add("@Compression", SqliteType.Integer);
        var pBlobData = blobCmd.Parameters.Add("@Data", SqliteType.Blob);

        await using var manifestCmd = conn.CreateCommand();
        manifestCmd.Transaction = tx;
        manifestCmd.CommandText = """
            INSERT INTO ContentManifest (VersionId, Path, ContentId)
            VALUES (@VersionId, @Path, @ContentId)
            ON CONFLICT(VersionId, Path) DO NOTHING;
            """;
        manifestCmd.Parameters.AddWithValue("@VersionId", versionId);
        var pManifestPath = manifestCmd.Parameters.Add("@Path", SqliteType.Text);
        var pManifestContentId = manifestCmd.Parameters.Add("@ContentId", SqliteType.Integer);

        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;

            using var entryStream = entry.Open();
            using var entryMs = new MemoryStream();
            await entryStream.CopyToAsync(entryMs, cancellationToken);
            var fileData = entryMs.ToArray();

            pBlobHash.Value = SHA256.HashData(fileData);
            pBlobSize.Value = fileData.Length;
            pBlobCompr.Value = (byte)ContentCompressionScheme.None;
            pBlobData.Value = fileData;
            var contentId = (long)(await blobCmd.ExecuteScalarAsync(cancellationToken))!;

            pManifestPath.Value = NormalizePath(entry.FullName);
            pManifestContentId.Value = contentId;
            await manifestCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        return versionId;
    }

    private static async Task<long> InsertVersionAsync(
        SqliteConnection conn, SqliteTransaction tx, byte[] hash, byte[]? zipHash,
        string? forkId, string? forkVersion, string engineVersion, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ContentVersion (Hash, ForkId, ForkVersion, LastUsed, ZipHash)
            VALUES (@Hash, @ForkId, @ForkVersion, @LastUsed, @ZipHash);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@Hash", hash);
        cmd.Parameters.AddWithValue("@ForkId", (object?)forkId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@ForkVersion", (object?)forkVersion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@LastUsed", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@ZipHash", (object?)zipHash ?? DBNull.Value);
        return (long)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task InsertEngineDependencyAsync(
        SqliteConnection conn, SqliteTransaction tx, long versionId, string engineVersion, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO ContentEngineDependency (VersionId, ModuleName, ModuleVersion) VALUES (@VersionId, 'Robust', @EngineVersion);";
        cmd.Parameters.AddWithValue("@VersionId", versionId);
        cmd.Parameters.AddWithValue("@EngineVersion", engineVersion);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string NormalizePath(string path)
    {
        var norm = path.Replace('\\', '/');
        return norm.StartsWith('/') ? norm[1..] : norm;
    }
}
