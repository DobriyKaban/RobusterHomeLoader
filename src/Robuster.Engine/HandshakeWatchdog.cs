using System.Threading;

namespace Robuster.Engine;

/// <summary>
/// Where the client's own <c>net:</c> log stands in the handshake. The stages are read from the
/// child process output, so they describe what the engine actually did, not what we hope it did.
/// </summary>
public enum HandshakeStage
{
    /// <summary>No connect attempt seen yet.</summary>
    Idle,

    /// <summary>The client resolved the station and is knocking on the UDP port.</summary>
    Resolving,

    /// <summary>The transport accepted the connection; the login handshake is in flight.</summary>
    TransportConnected,

    /// <summary>The station answered with a login success; the client is in its lobby.</summary>
    Completed,

    /// <summary>The handshake ended for a reason that is not a success (see <see cref="HandshakeVerdict"/>).</summary>
    Failed
}

/// <summary>Why the handshake stopped.</summary>
public enum HandshakeOutcome
{
    /// <summary>The station answered and the client is connected.</summary>
    Completed,

    /// <summary>The station accepted the transport connection and then never answered the login
    /// handshake. This is the station hanging inside its own approval step, not a network failure:
    /// a broken route produces a transport error instead, and a refusal produces a disconnect
    /// message. Only a station that got as far as the encryption request can produce this.</summary>
    ServerSilent,

    /// <summary>The auth server rejected the token (401/403) during the handshake.</summary>
    AuthRejected,

    /// <summary>The station answered, but with a refusal or an error.</summary>
    Refused,

    /// <summary>The player closed the client while the handshake was still running.</summary>
    Interrupted
}

/// <summary>Terminal observation of one handshake.</summary>
public sealed record HandshakeVerdict(HandshakeOutcome Outcome, string Reason, TimeSpan Elapsed);

/// <summary>
/// Follows the handshake of a launched client and refuses to let it hang unnoticed.
///
/// Robust's client handshake has no timeout of its own: after the transport reports
/// <c>Connected</c>, <c>AwaitData</c> waits for the station's reply until the transport layer gives
/// up roughly a minute later. While that wait runs, the player sees one frozen line —
/// "Подключение к серверу…" — and nothing in the launcher changes, which is indistinguishable from
/// a launcher that is thinking. A station that hangs inside its own login approval (it sends the
/// encryption request and then never sends the login success) therefore looks like an eternal
/// connect. This watchdog puts a clock on that gap and turns it into a verdict the launcher can
/// show, so the player learns within seconds that the station is the problem, not the launcher.
/// </summary>
public sealed class HandshakeWatchdog : IDisposable
{
    /// <summary>How long the station may stay silent after accepting the transport connection.</summary>
    public static readonly TimeSpan DefaultStallGrace = TimeSpan.FromSeconds(45);

    private readonly object _gate = new();
    private readonly TimeSpan _stallGrace;
    private readonly Timer _stallTimer;
    private DateTime _transportConnectedUtc;
    private bool _settled;

    public HandshakeWatchdog(TimeSpan? stallGrace = null)
    {
        _stallGrace = stallGrace ?? DefaultStallGrace;
        // One-shot: the timer is only armed when the transport connects, and disarmed the moment
        // anything terminal arrives.
        _stallTimer = new Timer(_ => OnStallExpired(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public HandshakeStage Stage { get; private set; } = HandshakeStage.Idle;

    /// <summary>Raised whenever the handshake moves to a new stage. May fire on the reader thread.</summary>
    public event Action<HandshakeStage>? StageChanged;

    /// <summary>Raised exactly once, when the handshake ends. May fire on the timer or reader thread.</summary>
    public event Action<HandshakeVerdict>? Verdict;

    /// <summary>Feed one line of the client's stdout/stderr here. Cheap: unrelated lines are dropped.</summary>
    public void Observe(string? line)
    {
        if (line is null || line.Length == 0) return;
        // Every line we care about comes from the networking log category. The engine also prints
        // megabytes of shader extension dumps, so gate on the marker before matching anything else.
        if (line.IndexOf("net:", StringComparison.Ordinal) < 0) return;

        HandshakeStage? nextStage = null;
        HandshakeVerdict? verdict = null;

        lock (_gate)
        {
            if (_settled) return;

            if (line.Contains("Handshake completed", StringComparison.Ordinal))
            {
                _settled = true;
                _stallTimer.Change(Timeout.Infinite, Timeout.Infinite);
                Stage = HandshakeStage.Completed;
                nextStage = HandshakeStage.Completed;
                verdict = new HandshakeVerdict(
                    HandshakeOutcome.Completed,
                    "Станция ответила на рукопожатие, клиент в лобби.",
                    Elapsed());
            }
            else if (line.Contains("Status changed to Connected", StringComparison.Ordinal))
            {
                Stage = HandshakeStage.TransportConnected;
                _transportConnectedUtc = DateTime.UtcNow;
                _stallTimer.Change(_stallGrace, Timeout.InfiniteTimeSpan);
                nextStage = HandshakeStage.TransportConnected;
            }
            else if (line.Contains("Attempting to connect to", StringComparison.Ordinal))
            {
                Stage = HandshakeStage.Resolving;
                nextStage = HandshakeStage.Resolving;
            }
            else if (line.Contains("Status changed to Disconnected", StringComparison.Ordinal))
            {
                // The station ended the connection during the handshake. The reason string it put in
                // the packet is the whole diagnosis, so keep it verbatim.
                var reason = ExtractReason(line);
                _settled = true;
                _stallTimer.Change(Timeout.Infinite, Timeout.Infinite);
                Stage = HandshakeStage.Failed;
                nextStage = HandshakeStage.Failed;
                verdict = new HandshakeVerdict(ClassifyDisconnect(reason), reason, Elapsed());
            }
            else if (line.Contains("Exception during handshake", StringComparison.Ordinal))
            {
                var reason = Summarize(line);
                _settled = true;
                _stallTimer.Change(Timeout.Infinite, Timeout.Infinite);
                Stage = HandshakeStage.Failed;
                nextStage = HandshakeStage.Failed;
                verdict = new HandshakeVerdict(Classify(reason), reason, Elapsed());
            }
            else if (line.Contains("Client shutting down", StringComparison.Ordinal))
            {
                // The player pressed Exit (or closed the window) while the handshake was pending.
                // That is not a failure of the station and must not be reported as one.
                _settled = true;
                _stallTimer.Change(Timeout.Infinite, Timeout.Infinite);
                Stage = HandshakeStage.Failed;
                nextStage = HandshakeStage.Failed;
                verdict = new HandshakeVerdict(HandshakeOutcome.Interrupted, "Клиент закрыт игроком.", Elapsed());
            }
        }

        if (nextStage is { } s) StageChanged?.Invoke(s);
        if (verdict is { } v) Verdict?.Invoke(v);
    }

    /// <summary>Stop the stall clock without producing a verdict (client already gone).</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _settled = true;
        }
        _stallTimer.Dispose();
    }

    private TimeSpan Elapsed()
        => _transportConnectedUtc == default ? TimeSpan.Zero : DateTime.UtcNow - _transportConnectedUtc;

    private void OnStallExpired()
    {
        HandshakeVerdict? verdict = null;

        lock (_gate)
        {
            if (_settled || Stage != HandshakeStage.TransportConnected) return;
            _settled = true;
            Stage = HandshakeStage.Failed;
            verdict = new HandshakeVerdict(
                HandshakeOutcome.ServerSilent,
                $"Станция приняла соединение и молчала {_stallGrace.TotalSeconds:F0} с, не отвечая на рукопожатие.",
                Elapsed());
        }

        StageChanged?.Invoke(HandshakeStage.Failed);
        Verdict?.Invoke(verdict);
    }

    private static string ExtractReason(string line)
    {
        var marker = line.IndexOf("reason: \"", StringComparison.Ordinal);
        if (marker < 0) return line.Trim();
        var start = marker + "reason: \"".Length;
        var end = line.IndexOf('"', start);
        return end > start ? line[start..end] : line[start..];
    }

    private static HandshakeOutcome ClassifyDisconnect(string reason)
        => reason.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            ? HandshakeOutcome.ServerSilent
            : HandshakeOutcome.Refused;

    private static HandshakeOutcome Classify(string reason)
        => reason.Contains("401", StringComparison.Ordinal) || reason.Contains("403", StringComparison.Ordinal)
            ? HandshakeOutcome.AuthRejected
            : reason.Contains("timed out", StringComparison.OrdinalIgnoreCase)
                ? HandshakeOutcome.ServerSilent
                : HandshakeOutcome.Refused;

    /// <summary>
    /// The exception line is one long stack trace; the launcher shows the first sentence of it and
    /// the message it carries, which is where the engine puts "401 (Unauthorized)" and friends.
    /// </summary>
    private static string Summarize(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length <= 300 ? trimmed : trimmed[..300] + "…";
    }
}
