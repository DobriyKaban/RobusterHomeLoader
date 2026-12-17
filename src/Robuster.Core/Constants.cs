namespace Robuster.Core;

public static class Constants
{
    public const string LauncherName = "RobusterHomeLoader";
    public const string LauncherVersion = "1.0.0";

    // SS14 Infrastructure URLs
    public static readonly string[] AuthUrls =
    [
        "https://auth.spacestation14.com/",
        "https://auth.fallback.spacestation14.com/"
    ];

    public static readonly string[] DefaultHubUrls =
    [
        "https://hub.spacestation14.com/",
        "https://hub.fallback.spacestation14.com/"
    ];

    public static readonly string[] RobustBuildsUrls =
    [
        "https://robust-builds.cdn.spacestation14.com/",
        "https://robust-builds.fallback.cdn.spacestation14.com/"
    ];

    public const string FallbackUsername = "SpaceExplorer";
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan TokenRefreshThreshold = TimeSpan.FromDays(15);

    /// <summary>
    /// How long a station may hold the login handshake after its transport accepted the connection.
    ///
    /// Measured on the live deadspace14 cluster (2026-12-17): a station that intends to answer sends
    /// its login success within the same second the transport reports Connected — sf and f1 completed
    /// the handshake in under a second, and the session where the auth server rejected the token still
    /// answered in 0.7 s. The stations that hang (f2, f3) stay silent for the transport's own ~60 s
    /// and then drop with "Connection timed out". The gap between healthy and hung is therefore
    /// measured in single seconds, and twelve is already an order of magnitude above the fastest
    /// honest answer. Anything longer is not caution but the player staring at "Подключение к
    /// серверу…" until they close the game themselves — which is exactly what happened at 45 s: the
    /// launcher reached its verdict only after the player had pressed Exit, so the fallback never ran
    /// and the hang looked eternal.
    /// </summary>
    public static readonly TimeSpan HandshakeStallGrace = TimeSpan.FromSeconds(12);
}
