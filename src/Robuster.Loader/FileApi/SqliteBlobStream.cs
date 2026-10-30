using Microsoft.Data.Sqlite;
using SQLitePCL;
using static SQLitePCL.raw;

namespace Robuster.Loader.FileApi;

internal sealed class SqliteBlobStream : Stream
{
    private readonly sqlite3_blob _blob;
    private readonly bool _ownsBlob;
    private int _length;
    private int _pos;
    private bool _disposed;

    public SqliteBlobStream(sqlite3_blob blob, bool canWrite, bool ownsBlob)
    {
        _blob = blob;
        _ownsBlob = ownsBlob;
        CanWrite = canWrite;
        _length = sqlite3_blob_bytes(blob);
    }

    public static SqliteBlobStream Open(
        sqlite3 con,
        string db,
        string table,
        string column,
        long rowId,
        bool canWrite)
    {
        var rc = sqlite3_blob_open(con, db, table, column, rowId, canWrite ? 1 : 0, out var blob);
        if (rc != SQLITE_OK)
        {
            blob.Dispose();
            SqliteException.ThrowExceptionForRC(rc, con);
        }

        return new SqliteBlobStream(blob, canWrite, true);
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;

        if (_ownsBlob)
            _blob.Dispose();
    }

    public void Reopen(long newRowId)
    {
        ThrowIfDisposed();
        var rc = sqlite3_blob_reopen(_blob, newRowId);
        if (rc != SQLITE_OK)
            throw new InvalidOperationException($"Failed to reopen blob with rowId {newRowId}");

        _length = sqlite3_blob_bytes(_blob);
        _pos = 0;
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ThrowIfDisposed();
        var available = Math.Min(count, _length - _pos);
        if (available <= 0) return 0;

        var rc = sqlite3_blob_read(_blob, buffer.AsSpan(offset, available), _pos);
        if (rc != SQLITE_OK)
            throw new InvalidOperationException("Failed to read from SQLite blob");

        _pos += available;
        return available;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        ThrowIfDisposed();
        long newPos = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _pos + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };

        if (newPos < 0 || newPos > _length)
            throw new ArgumentOutOfRangeException(nameof(offset));

        _pos = (int)newPos;
        return _pos;
    }

    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite { get; }
    public override long Length => _length;
    public override long Position
    {
        get => _pos;
        set => Seek(value, SeekOrigin.Begin);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
