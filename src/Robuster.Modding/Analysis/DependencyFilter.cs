namespace Robuster.Modding.Analysis;

public static class DependencyFilter
{
    private static readonly HashSet<string> ExactMatches = new(StringComparer.OrdinalIgnoreCase)
    {
        "System",
        "Microsoft",
        "mscorlib",
        "netstandard",
        "MinHook.NET",
        "ImGui.NET",
        "KeraLua",
        "NLua",
        "Newtonsoft.Json",
        "SocketIOClient",
        "0Harmony",
        "Mono.Cecil"
    };

    private static readonly string[] ExcludedPrefixes =
    [
        "System.",
        "Microsoft.",
        "WindowsBase",
        "PresentationCore",
        "PresentationFramework",
        "UIAutomation",
        "WinRT",
        "SpaceWizards.",
        "Robust.",
        "Lidgren.",
        "Hexa.",
        "HexaGen.",
        "WebView2",
        "MonoMod",
        "Mono.",
        "SQLitePCLRaw",
        "Avalonia"
    ];

    public static bool IsExcluded(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (ExactMatches.Contains(name)) return true;

        for (var i = 0; i < ExcludedPrefixes.Length; i++)
        {
            if (name.StartsWith(ExcludedPrefixes[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
