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
}
