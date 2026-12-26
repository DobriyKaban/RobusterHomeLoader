using System.Text.Json.Serialization;

namespace Robuster.Core.Hub;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuthMode
{
    [JsonPropertyName("disabled")] Disabled = 0,
    [JsonPropertyName("optional")] Optional = 1,
    [JsonPropertyName("required")] Required = 2
}

public record ServerAuthInformation(
    [property: JsonPropertyName("mode")] AuthMode Mode,
    [property: JsonPropertyName("public_key")] string? PublicKey
);

public record ServerBuildInformation(
    [property: JsonPropertyName("engine_version")] string EngineVersion,
    [property: JsonPropertyName("fork_id")] string ForkId,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("download_url")] string? DownloadUrl,
    [property: JsonPropertyName("manifest_url")] string? ManifestUrl,
    [property: JsonPropertyName("manifest_download_url")] string? ManifestDownloadUrl,
    [property: JsonPropertyName("hash")] string? Hash,
    [property: JsonPropertyName("manifest_hash")] string? ManifestHash,
    [property: JsonPropertyName("acz")] bool Acz
);

public record HubServerEntry(
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("statusData")] HubServerStatusData? StatusData,
    [property: JsonPropertyName("inferredTags")] string[]? InferredTags
);

public record HubServerStatusData(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("players")] int Players,
    [property: JsonPropertyName("soft_max_players")] int SoftMaxPlayers,
    [property: JsonPropertyName("tags")] string[]? Tags,
    [property: JsonPropertyName("round_start_time")] string? RoundStartTime,
    [property: JsonPropertyName("map")] string? Map,
    [property: JsonPropertyName("preset")] string? Preset
);

public sealed record ServerInfoLink(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("icon")] string? Icon,
    [property: JsonPropertyName("url")] string Url
);

public class ServerInfo
{
    [JsonPropertyName("connect_address")]
    public string? ConnectAddress { get; set; }

    [JsonPropertyName("build")]
    public ServerBuildInformation? Build { get; set; }

    [JsonPropertyName("auth")]
    public ServerAuthInformation? Auth { get; set; }

    [JsonPropertyName("desc")]
    public string? Description { get; set; }

    [JsonPropertyName("links")]
    public ServerInfoLink[]? Links { get; set; }
}

public class ServerDisplayItem
{
    public required string Address { get; set; }
    public required string Name { get; set; }
    public int Players { get; set; }
    public int MaxPlayers { get; set; }
    public string? Map { get; set; }
    public string? GameMode { get; set; }
    public string? Description { get; set; }
    public string[] Tags { get; set; } = [];
    public int PingMs { get; set; } = -1;
    public bool IsFavorite { get; set; }
    public string? RoundStartTime { get; set; }
}
