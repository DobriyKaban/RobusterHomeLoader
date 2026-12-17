using Robuster.Engine;
using Xunit;

namespace Robuster.Tests;

/// <summary>
/// Handshake observations taken verbatim from the client logs of 2026-12-17: f2 and f3 accepted the
/// transport and then stopped answering, f1 and sf answered, and one earlier session died on a 401
/// after the launcher rotated the token out from under its own client. These are the four shapes a
/// station can present, and the launcher has to name each one while the player is still looking at
/// the frozen "Подключение к серверу…" dialog.
/// </summary>
public sealed class HandshakeWatchdogTests
{
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(400);

    private const string ResolveLine = "[DEBG] net: Attempting to connect to f2.deadspace14.net port 1213";
    private const string InitiatedLine = "[DEBG] net: \"185.97.255.17:1213\": Status changed to InitiatedConnect, reason: \"user called connect\"";
    private const string ConnectedLine = "[DEBG] net: \"185.97.255.17:1213\": Status changed to Connected, reason: \"Connected to 6291FF8857837684\"";
    private const string CompletedLine = "[DEBG] net: Handshake completed, connection established.";
    private const string TimedOutLine = "[DEBG] net: \"185.97.255.17:1213\": Status changed to Disconnected, reason: \"Connection timed out\"";
    private const string UnauthorizedLine = "[ERRO] net: Exception during handshake: System.Net.Http.HttpRequestException: Response status code does not indicate success: 401 (Unauthorized).";
    private const string ShutdownLine = "[INFO] net: Resetting NetManager: Client shutting down";

    [Fact]
    public void SilentStation_IsReportedAsStall_WithinGrace()
    {
        var (watchdog, verdicts, stages) = Watch();

        watchdog.Observe(ResolveLine);
        watchdog.Observe(InitiatedLine);
        watchdog.Observe(ConnectedLine);

        var verdict = Await(verdicts);
        Assert.Equal(HandshakeOutcome.ServerSilent, verdict.Outcome);
        Assert.True(verdict.Elapsed >= Grace);
        Assert.Equal(HandshakeStage.Failed, watchdog.Stage);

        List<HandshakeStage> observed;
        lock (stages) observed = [.. stages];
        Assert.Equal(
            new[] { HandshakeStage.Resolving, HandshakeStage.TransportConnected, HandshakeStage.Failed },
            observed);
    }

    [Fact]
    public void AnsweringStation_Completes_AndCancelsTheStallClock()
    {
        var (watchdog, verdicts, _) = Watch();

        watchdog.Observe(ResolveLine);
        watchdog.Observe(ConnectedLine);
        watchdog.Observe(CompletedLine);

        var verdict = Await(verdicts);
        Assert.Equal(HandshakeOutcome.Completed, verdict.Outcome);
        Assert.Equal(HandshakeStage.Completed, watchdog.Stage);

        // The clock armed on "Connected" must not fire afterwards: a completed handshake that also
        // produced a stall verdict would tell the player the station hung right after it answered.
        Thread.Sleep((int)Grace.TotalMilliseconds * 2);
        Assert.Single(verdicts);
    }

    [Fact]
    public void TransportTimeout_IsStillSilence_NotARefusal()
    {
        var (watchdog, verdicts, _) = Watch(TimeSpan.FromMilliseconds(50));

        watchdog.Observe(ConnectedLine);
        watchdog.Observe(TimedOutLine);

        var verdict = Await(verdicts);
        Assert.Equal(HandshakeOutcome.ServerSilent, verdict.Outcome);
    }

    [Fact]
    public void RejectedToken_IsReportedAsAuthFailure_NotNetwork()
    {
        var (watchdog, verdicts, _) = Watch();

        watchdog.Observe(ConnectedLine);
        watchdog.Observe(UnauthorizedLine);

        var verdict = Await(verdicts);
        Assert.Equal(HandshakeOutcome.AuthRejected, verdict.Outcome);
        Assert.Contains("401", verdict.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void StationRefusal_KeepsItsOwnReason()
    {
        var (watchdog, verdicts, _) = Watch();

        watchdog.Observe(ConnectedLine);
        watchdog.Observe("""[DEBG] net: "185.97.255.17:1213": Status changed to Disconnected, reason: "Connecting to this server requires authentication" """);

        var verdict = Await(verdicts);
        Assert.Equal(HandshakeOutcome.Refused, verdict.Outcome);
        Assert.Equal("Connecting to this server requires authentication", verdict.Reason);
    }

    [Fact]
    public void PlayerClosingTheClient_IsNotAStationFailure()
    {
        var (watchdog, verdicts, _) = Watch();

        watchdog.Observe(ConnectedLine);
        watchdog.Observe(ShutdownLine);

        var verdict = Await(verdicts);
        Assert.Equal(HandshakeOutcome.Interrupted, verdict.Outcome);
    }

    [Fact]
    public void OnlyOneVerdict_SurvivesRacingLines()
    {
        var (watchdog, verdicts, _) = Watch();

        watchdog.Observe(ConnectedLine);
        watchdog.Observe(UnauthorizedLine);
        watchdog.Observe(TimedOutLine);
        watchdog.Observe(CompletedLine);
        watchdog.Observe(ShutdownLine);

        Await(verdicts);
        Thread.Sleep((int)Grace.TotalMilliseconds * 2);
        Assert.Single(verdicts);
        Assert.Equal(HandshakeOutcome.AuthRejected, verdicts[0].Outcome);
    }

    [Fact]
    public void EngineNoiseAndLoaderSpam_DoNotMoveTheStage()
    {
        var (watchdog, verdicts, _) = Watch(TimeSpan.FromMilliseconds(50));

        watchdog.Observe("[DEBG] clyde.ogl: OpenGL Extensions: GL_AMD_multi_draw_indirect GL_ARB_base_instance");
        watchdog.Observe("[LOADER ZIP] TryOpen Textures/anything.rsi.json");
        watchdog.Observe("[INFO] szr: Serializer Types Hash: 0E2A7D330F36977773D5ABBBCA3A358B69021EE5");
        watchdog.Observe(null);
        watchdog.Observe("");

        Thread.Sleep(200);
        Assert.Equal(HandshakeStage.Idle, watchdog.Stage);
        Assert.Empty(verdicts);
    }

    [Fact]
    public void InitiatedConnect_DoesNotArmTheStallClock()
    {
        var (watchdog, verdicts, _) = Watch(TimeSpan.FromMilliseconds(50));

        watchdog.Observe(ResolveLine);
        watchdog.Observe(InitiatedLine);

        Thread.Sleep(200);
        Assert.Equal(HandshakeStage.Resolving, watchdog.Stage);
        Assert.Empty(verdicts);
    }

    private static (HandshakeWatchdog, List<HandshakeVerdict>, List<HandshakeStage>) Watch(TimeSpan? grace = null)
    {
        var verdicts = new List<HandshakeVerdict>();
        var stages = new List<HandshakeStage>();
        var watchdog = new HandshakeWatchdog(grace ?? Grace);
        watchdog.Verdict += v => { lock (verdicts) verdicts.Add(v); };
        watchdog.StageChanged += s => { lock (stages) stages.Add(s); };
        return (watchdog, verdicts, stages);
    }

    private static HandshakeVerdict Await(List<HandshakeVerdict> verdicts, int timeoutMs = 5000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            lock (verdicts)
            {
                if (verdicts.Count > 0) return verdicts[0];
            }
            Thread.Sleep(20);
        }
        throw new TimeoutException("The watchdog produced no verdict in time.");
    }
}
