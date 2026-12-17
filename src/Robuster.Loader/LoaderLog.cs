namespace Robuster.Loader;

/// <summary>
/// Opt-in trace logging for the loader's file APIs, switched on with ROBUSTER_LOADER_VERBOSE=1.
/// </summary>
/// <remarks>
/// Resource probes are not rare events. The engine is mounted from a zip and the content from the
/// database as two separate tiers, so the engine's resource manager calls TryOpen once per tier per
/// read, and a session that preloads 7 083 RSIs printed forty-four thousand lines to stdout. Every
/// one of those was a Console.WriteLine into the pipe the launcher redirects the child's output to,
/// and the launcher side flushed its log file once per line — so the game's main thread parked in a
/// write syscall waiting for the reader to catch up.
///
/// That matters for the handshake: Robust pumps incoming network messages on the main thread, so a
/// main thread blocked on console output never reads the server's replies and the connection dies
/// with "Connection timed out" after the transport has already reported itself Connected. Startup
/// messages stay on Console directly — there are about fifteen of them, and they are the only
/// evidence of what went wrong when the loader itself fails to boot the engine.
/// </remarks>
internal static class LoaderLog
{
    private static readonly bool _enabled =
        Environment.GetEnvironmentVariable("ROBUSTER_LOADER_VERBOSE") is "1" or "true" or "yes";

    /// <summary>
    /// Concatenated rather than interpolated, so a disabled trace allocates nothing on a hot path.
    /// </summary>
    internal static void Trace(string prefix, string subject)
    {
        if (_enabled)
            Console.WriteLine(prefix + subject);
    }
}
