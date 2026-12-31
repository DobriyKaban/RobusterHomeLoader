using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Robuster.Core.Storage;

namespace Robuster.Engine;

public sealed record HwidSpooferOptions(
    bool Enabled,
    bool BindToAccount,
    string ForcedModernHwid,
    string ForcedLegacyHwid,
    bool DisallowAuthHwid)
{
    public const string KeyEnabled = "hwid.enabled";
    public const string KeyBindToAccount = "hwid.bind_to_account";
    public const string KeyForcedModern = "hwid.forced_modern";
    public const string KeyForcedLegacy = "hwid.forced_legacy";
    public const string KeyDisallowAuth = "hwid.disallow_auth";

    private static readonly Regex Hex64Pattern = new("^$|^[A-F0-9]{64}$", RegexOptions.Compiled);

    public static HwidSpooferOptions Default => new(
        Enabled: false,
        BindToAccount: false,
        ForcedModernHwid: string.Empty,
        ForcedLegacyHwid: string.Empty,
        DisallowAuthHwid: false);

    public static bool IsValidHex(string? value) =>
        value == null || Hex64Pattern.IsMatch(value.Trim().ToUpperInvariant());

    public static string NormalizeHex(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.ToUpperInvariant().Where(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')).ToArray());

    public static string GenerateRandomHex(int byteLength = 32)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        return Convert.ToHexString(bytes);
    }

    public static async Task<HwidSpooferOptions> LoadAsync(ConfigRepository config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var enabled = await config.GetValueAsync(KeyEnabled, false);
        var bindToAccount = await config.GetValueAsync(KeyBindToAccount, false);
        var forcedModern = await config.GetValueAsync(KeyForcedModern, string.Empty) ?? string.Empty;
        var forcedLegacy = await config.GetValueAsync(KeyForcedLegacy, string.Empty) ?? string.Empty;
        var disallowAuth = await config.GetValueAsync(KeyDisallowAuth, false);

        return new HwidSpooferOptions(enabled, bindToAccount, forcedModern, forcedLegacy, disallowAuth);
    }

    public static async Task SaveAsync(ConfigRepository config, HwidSpooferOptions options)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(options);

        await config.SetValueAsync(KeyEnabled, options.Enabled);
        await config.SetValueAsync(KeyBindToAccount, options.BindToAccount);
        await config.SetValueAsync(KeyForcedModern, NormalizeHex(options.ForcedModernHwid));
        await config.SetValueAsync(KeyForcedLegacy, NormalizeHex(options.ForcedLegacyHwid));
        await config.SetValueAsync(KeyDisallowAuth, options.DisallowAuthHwid);
    }
}

