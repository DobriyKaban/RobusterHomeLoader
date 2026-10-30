using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace Robuster.Engine;

public class RobustBuildsManifest : Dictionary<string, RobustBuildVersionData>
{
}

public class RobustBuildVersionData
{
    [JsonPropertyName("insecure")]
    public bool Insecure { get; set; }

    [JsonPropertyName("redirect")]
    public string? RedirectVersion { get; set; }

    [JsonPropertyName("platforms")]
    public Dictionary<string, RobustBuildPlatformData>? Platforms { get; set; }
}

public class RobustBuildPlatformData
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = default!;

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = default!;

    [JsonPropertyName("sig")]
    public string Sig { get; set; } = default!;
}

public static class PlatformHelper
{
    public static string GetCurrentPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "win-x64",
                Architecture.Arm64 => "win-arm64",
                Architecture.X86 => "win-x86",
                _ => "win-x64"
            };
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "linux-x64",
                Architecture.Arm64 => "linux-arm64",
                Architecture.Arm => "linux-arm",
                _ => "linux-x64"
            };
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "osx-arm64",
                Architecture.X64 => "osx-x64",
                _ => "osx-x64"
            };
        }

        return "win-x64";
    }
}
