using Microsoft.Data.Sqlite;

namespace Robuster.Core.Storage;

/// <summary>What the last handshake with a station ended in.</summary>
public enum ServerVerdict
{
    /// <summary>The station answered the login handshake.</summary>
    Ok,

    /// <summary>The station accepted the transport connection and then stopped answering.</summary>
    Silent,

    /// <summary>The auth server rejected the token during the handshake.</summary>
    AuthRejected,

    /// <summary>The station answered with a refusal or an error.</summary>
    Refused,

    /// <summary>The player closed the client before the handshake finished.</summary>
    Interrupted
}

public record ServerHealthEntry(
    string Address,
    string? ForkId,
    string? BuildVersion,
    ServerVerdict Verdict,
    string? Detail,
    int Failures,
    DateTimeOffset LastChecked);

/// <summary>
/// Per-station handshake outcomes, remembered between launches.
///
/// A station that hangs inside its own login approval looks, from the player's seat, exactly like a
/// launcher that cannot connect: the client's dialog freezes on "Подключение к серверу…". The
/// launcher can tell the two apart — it sees the client's log — but only for as long as this
/// process runs. Recording the verdict makes the difference survive a restart, so the fourth click
/// on a dead station can be answered with "this station already went silent three times today"
/// instead of another minute of silence, and so a station that did answer once can be offered as
/// the working alternative of the same build.
/// </summary>
public class ServerHealthRepository(DatabaseService db)
{
    public async Task<ServerHealthEntry> RecordAsync(
        string address,
        string? forkId,
        string? buildVersion,
        ServerVerdict verdict,
        string? detail)
    {
        var now = DateTimeOffset.UtcNow;
        var countsAsFailure = verdict is ServerVerdict.Silent or ServerVerdict.Refused or ServerVerdict.AuthRejected;

        await using var conn = await db.CreateConnectionAsync();
        await using (var upsert = conn.CreateCommand())
        {
            upsert.CommandText = """
                INSERT INTO ServerHealth (Address, ForkId, BuildVersion, Verdict, Detail, Failures, LastChecked)
                VALUES (@Address, @ForkId, @BuildVersion, @Verdict, @Detail, @FailureStep, @Now)
                ON CONFLICT(Address) DO UPDATE SET
                    ForkId = excluded.ForkId,
                    BuildVersion = excluded.BuildVersion,
                    Verdict = excluded.Verdict,
                    Detail = excluded.Detail,
                    Failures = CASE
                        WHEN excluded.Verdict = 'Ok' THEN 0
                        ELSE ServerHealth.Failures + 1
                    END,
                    LastChecked = excluded.LastChecked;
                """;
            upsert.Parameters.AddWithValue("@Address", address);
            upsert.Parameters.AddWithValue("@ForkId", (object?)forkId ?? DBNull.Value);
            upsert.Parameters.AddWithValue("@BuildVersion", (object?)buildVersion ?? DBNull.Value);
            upsert.Parameters.AddWithValue("@Verdict", verdict.ToString());
            upsert.Parameters.AddWithValue("@Detail", (object?)detail ?? DBNull.Value);
            // Insert path only: on an existing row the SQL above decides the counter itself.
            upsert.Parameters.AddWithValue("@FailureStep", countsAsFailure ? 1 : 0);
            upsert.Parameters.AddWithValue("@Now", now.ToString("O"));
            await upsert.ExecuteNonQueryAsync();
        }

        // Read back instead of using INSERT ... RETURNING: the SQLite build shipped with the
        // bundled provider predates that syntax, and the launcher must work on it.
        var stored = await ReadByAddressAsync(conn, address);
        return stored ?? new ServerHealthEntry(address, forkId, buildVersion, verdict, detail, countsAsFailure ? 1 : 0, now);
    }

    public async Task<ServerHealthEntry?> GetAsync(string address)
    {
        await using var conn = await db.CreateConnectionAsync();
        return await ReadByAddressAsync(conn, address);
    }

    private const string SelectColumns =
        "Address, ForkId, BuildVersion, Verdict, Detail, Failures, LastChecked";

    private static async Task<ServerHealthEntry?> ReadByAddressAsync(SqliteConnection conn, string address)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {SelectColumns} FROM ServerHealth WHERE Address = @Address";
        cmd.Parameters.AddWithValue("@Address", address);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    /// <summary>
    /// Other stations that run the same fork build and were last seen answering the handshake.
    /// Same build matters: it is the only guarantee that switching station does not mean switching
    /// content, so the suggestion cannot send the player to a different game version.
    /// </summary>
    public async Task<List<ServerHealthEntry>> GetWorkingAlternativesAsync(
        string? forkId,
        string? buildVersion,
        string excludeAddress,
        int limit = 3)
    {
        if (string.IsNullOrEmpty(forkId) || string.IsNullOrEmpty(buildVersion)) return [];

        await using var conn = await db.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns} FROM ServerHealth
            WHERE ForkId = @ForkId AND BuildVersion = @BuildVersion
              AND Address <> @Exclude AND Verdict = 'Ok'
            ORDER BY LastChecked DESC LIMIT @Limit;
            """;
        cmd.Parameters.AddWithValue("@ForkId", forkId);
        cmd.Parameters.AddWithValue("@BuildVersion", buildVersion);
        cmd.Parameters.AddWithValue("@Exclude", excludeAddress);
        cmd.Parameters.AddWithValue("@Limit", limit);

        var list = new List<ServerHealthEntry>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) list.Add(Read(reader));
        return list;
    }

    private static ServerHealthEntry Read(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.IsDBNull(1) ? null : reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        Enum.TryParse<ServerVerdict>(reader.GetString(3), out var v) ? v : ServerVerdict.Interrupted,
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt32(5),
        DateTimeOffset.Parse(reader.GetString(6)));
}
