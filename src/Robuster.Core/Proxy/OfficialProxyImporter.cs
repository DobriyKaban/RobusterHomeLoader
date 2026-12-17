using System.Text.Json;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;
using Serilog;

namespace Robuster.Core.Proxy;

/// <summary>
/// Reads the proxy profile the official SS14 launcher already uses.
///
/// The official launcher stores its proxy profiles in the Config table of its own database
/// (keys "LauncherProxyProfilesJson" and "LauncherProxySelectedProfileId"). Players who run a
/// local SOCKS5 endpoint (their VPN client, OrangeProxy, WireSocks, ...) already have a working
/// profile there, so Robuster adopts it instead of starting every session with no proxy at all.
/// </summary>
public static class OfficialProxyImporter
{
    private const string ProfilesKey = "LauncherProxyProfilesJson";
    private const string SelectedKey = "LauncherProxySelectedProfileId";

    private static readonly ILogger Logger = Log.ForContext(typeof(OfficialProxyImporter));

    /// <summary>
    /// Returns the profile the official launcher has selected, or null when no official
    /// launcher storage exposes a usable proxy.
    /// </summary>
    public static ProxyConfig? TryReadSelectedProxy()
    {
        foreach (var dbPath in OfficialLauncherStorage.EnumerateDatabases())
        {
            using var conn = OfficialLauncherStorage.OpenReadOnly(dbPath);
            if (conn == null) continue;

            try
            {
                var selectedId = OfficialLauncherStorage.ReadConfigValue(conn, SelectedKey);
                var profilesJson = OfficialLauncherStorage.ReadConfigValue(conn, ProfilesKey);
                if (string.IsNullOrWhiteSpace(profilesJson)) continue;

                var profile = PickProfile(profilesJson, selectedId);
                if (profile == null) continue;

                Logger.Information(
                    "Adopted proxy profile \"{Name}\" ({Kind} {Host}:{Port}) from official launcher storage {DbPath}",
                    profile.Value.Name, profile.Value.Kind, profile.Value.Host, profile.Value.Port, dbPath);

                return new ProxyConfig
                {
                    Enabled = true,
                    Kind = profile.Value.Kind,
                    Host = profile.Value.Host,
                    Port = profile.Value.Port,
                    Username = profile.Value.Username,
                    Password = profile.Value.Password
                };
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Failed to read proxy profiles from {DbPath}", dbPath);
            }
        }

        return null;
    }

    private static (string Name, ProxyKind Kind, string Host, int Port, string Username, string Password)? PickProfile(string profilesJson, string? selectedId)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(profilesJson);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) continue;

                var id = ReadString(element, "id");
                if (!string.IsNullOrWhiteSpace(selectedId) &&
                    !string.Equals(id, selectedId, StringComparison.OrdinalIgnoreCase))
                    continue;

                var host = ReadString(element, "host");
                var port = ReadInt(element, "port");
                if (string.IsNullOrWhiteSpace(host) || port is null or < 1 or > 65535)
                    continue;

                // The official launcher speaks SOCKS5; newer schemas carry an explicit type.
                var kindText = ReadString(element, "type") ?? ReadString(element, "kind") ?? "";
                var kind = kindText.Trim().ToUpperInvariant() switch
                {
                    "HTTP" or "HTTPS" => ProxyKind.Http,
                    _ => host.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? ProxyKind.Http : ProxyKind.Socks5
                };

                return (ReadString(element, "name") ?? "Official launcher proxy",
                    kind, host!, port.Value,
                    ReadString(element, "username") ?? "",
                    ReadString(element, "password") ?? "");
            }

            return null;
        }
    }

    private static string? ReadString(JsonElement element, string property)
    {
        foreach (var child in element.EnumerateObject())
        {
            if (!child.Name.Equals(property, StringComparison.OrdinalIgnoreCase)) continue;
            return child.Value.ValueKind switch
            {
                JsonValueKind.String => child.Value.GetString(),
                JsonValueKind.Number => child.Value.ToString(),
                _ => null
            };
        }

        return null;
    }

    private static int? ReadInt(JsonElement element, string property)
    {
        var raw = ReadString(element, property);
        return int.TryParse(raw, out var value) ? value : null;
    }
}
