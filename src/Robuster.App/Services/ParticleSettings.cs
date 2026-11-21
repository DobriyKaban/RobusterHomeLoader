using Robuster.Core.Storage;

namespace Robuster.App.Services;

public static class ParticleSettings
{
    public const string Orbs = "orbs";
    public const string Images = "images";

    private static ConfigRepository? _config;

    public static string Mode { get; private set; } = Orbs;

    public static event Action? Changed;

    public static void Init(ConfigRepository config)
    {
        _config = config;
        try
        {
            Mode = config.GetValueAsync("theme.particleMode", Orbs).GetAwaiter().GetResult() == Images ? Images : Orbs;
        }
        catch
        {
            Mode = Orbs;
        }
    }

    public static void SetMode(string mode)
    {
        Mode = mode == Images ? Images : Orbs;
        _config?.SetValueAsync("theme.particleMode", Mode);
        Changed?.Invoke();
    }
}