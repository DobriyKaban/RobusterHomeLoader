using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Robuster.App.Services;
using Robuster.Core.Hub;

namespace Robuster.App.ViewModels;

public sealed record ServerLinkViewModel(string Label, string IconKey, string Url);

public partial class ServerItemViewModel : ObservableObject
{
    public static ServerItemViewModel FromDisplayItem(ServerDisplayItem item, bool isFavorite) => new()
    {
        Address = item.Address,
        Name = item.Name,
        Players = item.Players,
        MaxPlayers = item.MaxPlayers,
        Map = item.Map,
        GameMode = item.GameMode,
        RoundStartTime = item.RoundStartTime,
        Tags = item.Tags,
        IsFavorite = isFavorite
    };

    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayerCountDisplay), nameof(CapacityPercent), nameof(PlayerCapacityBrush))] private int _players;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayerCountDisplay), nameof(CapacityPercent), nameof(PlayerCapacityBrush))] private int _maxPlayers;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayMap))] private string? _map;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayGameMode))] private string? _gameMode;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayDescription))] private string? _description;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RoundDurationDisplay), nameof(RoundStartedAtDisplay))] private string? _roundStartTime;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BadgeTags))] private string[] _tags = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PingDisplay), nameof(ConnectionStatus))] private int _pingMs = -1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FavoriteIcon), nameof(FavoriteBrush), nameof(FavoriteGeometry))] private bool _isFavorite;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isDetailsOpen;
    [ObservableProperty] private bool _isCustom;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayDescription))] private string? _detailedDescription;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayEngine))] private string? _engineVersion;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayFork))] private string? _forkId;
    [ObservableProperty] private string? _buildVersion;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayAuth))] private string? _authMode;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConnectionStatus))] private bool _isDetailsLoaded;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConnectionStatus), nameof(DisplayDescription))] private bool _isDetailsLoading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConnectionStatus))] private string? _detailsError;

    public ObservableCollection<ServerLinkViewModel> Links { get; } = [];
    public bool HasLinks => Links.Count > 0;

    private static readonly Regex UrlPattern = new(@"https?://[^\s<>\[\]()""']+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static async Task LoadDetailsAsync(HubApiClient hub, ServerItemViewModel server)
    {
        if (server.IsDetailsLoaded || server.IsDetailsLoading) return;
        server.IsDetailsLoading = true;
        server.DetailsError = null;
        try
        {
            var (info, ping) = await hub.QueryServerInfoAsync(server.Address);
            if (info == null)
            {
                server.DetailsError = "Сервер не ответил на запрос сведений.";
                return;
            }
            server.DetailedDescription = NormalizeDescription(info.Description);
            server.EngineVersion = info.Build?.EngineVersion;
            server.ForkId = info.Build?.ForkId;
            server.BuildVersion = info.Build?.Version;
            server.AuthMode = info.Auth?.Mode switch
            {
                Robuster.Core.Hub.AuthMode.Required => "Нужен аккаунт SS14",
                Robuster.Core.Hub.AuthMode.Optional => "Вход в аккаунт необязателен",
                Robuster.Core.Hub.AuthMode.Disabled => "Без авторизации",
                _ => "Требования к аккаунту не указаны"
            };
            server.ApplyLinks(info.Links, info.Description);
            server.PingMs = ping;
            server.IsDetailsLoaded = true;
        }
        catch
        {
            server.DetailsError = "Не удалось проверить подключение.";
        }
        finally
        {
            server.IsDetailsLoading = false;
        }
    }

    private static string? NormalizeDescription(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return raw.Replace("\r\n", "\n").Trim();
    }

    public void ApplyLinks(IEnumerable<ServerInfoLink>? explicitLinks, string? descriptionText)
    {
        Links.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (explicitLinks != null)
        {
            foreach (var link in explicitLinks)
            {
                if (!TryBuildSafeUri(link.Url, out var uri)) continue;
                if (!seen.Add(uri.AbsoluteUri)) continue;
                Links.Add(new ServerLinkViewModel(
                    ResolveLinkLabel(link.Name, uri),
                    ResolveLinkIcon(link.Icon, uri),
                    uri.AbsoluteUri));
            }
        }

        if (!string.IsNullOrWhiteSpace(descriptionText))
        {
            foreach (Match match in UrlPattern.Matches(descriptionText))
            {
                var candidate = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'');
                if (!TryBuildSafeUri(candidate, out var uri)) continue;
                if (!seen.Add(uri.AbsoluteUri)) continue;
                Links.Add(new ServerLinkViewModel(
                    ResolveLinkLabel(null, uri),
                    ResolveLinkIcon(null, uri),
                    uri.AbsoluteUri));
            }
        }

        OnPropertyChanged(nameof(HasLinks));
    }

    private static bool TryBuildSafeUri(string? raw, out Uri uri)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed) &&
            (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
        {
            uri = parsed;
            return true;
        }
        uri = null!;
        return false;
    }

    private static string ResolveLinkIcon(string? icon, Uri uri)
    {
        var key = icon?.Trim().ToLowerInvariant();
        if (key is "discord" or "github" or "telegram" or "wiki" or "forum")
            return key;
        if (key == "web")
            return "globe";

        var host = uri.Host.ToLowerInvariant();
        if (host.Contains("discord.gg") || host.Contains("discord.com") || host.Contains("discordapp.com"))
            return "discord";
        if (host.Contains("github.com") || host.Contains("gitlab."))
            return "github";
        if (host == "t.me" || host.EndsWith(".t.me") || host.Contains("telegram."))
            return "telegram";
        if (host.Contains("wiki"))
            return "wiki";
        if (host.Contains("forum"))
            return "forum";
        return "globe";
    }

    private static string ResolveLinkLabel(string? explicitName, Uri uri)
    {
        if (!string.IsNullOrWhiteSpace(explicitName))
            return explicitName.Trim();

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        if (host.Contains("discord.gg") || host.Contains("discord.com")) return "Discord";
        if (host.Contains("github.com")) return "GitHub";
        if (host == "t.me" || host.Contains("telegram")) return "Telegram";
        if (host.Contains("wiki")) return "Wiki";
        return host;
    }

    public string PlayerCountDisplay => MaxPlayers > 0 ? $"{Players} / {MaxPlayers}" : $"{Players}";
    public double CapacityPercent => MaxPlayers > 0 ? Math.Clamp((double)Players / MaxPlayers * 100, 0, 100) : 0;
    public string PingDisplay => PingMs >= 0 ? $"{PingMs} мс" : "Нет данных";
    public string DisplayMap => string.IsNullOrWhiteSpace(Map) ? "Карта не указана" : Map;
    public string DisplayGameMode => string.IsNullOrWhiteSpace(GameMode) ? "Не указан" : GameMode;
    public string FavoriteIcon => IsFavorite ? "star-filled" : "star";
    public IBrush FavoriteBrush => ThemeBrushes.Resolve(IsFavorite ? "Brass" : "TextFaint", IsFavorite ? "#C2A4F1" : "#9A8CAA");
    public IBrush PlayerCapacityBrush => MaxPlayers > 0 && Players >= MaxPlayers
        ? ThemeBrushes.Resolve("Danger", "#E592AB")
        : MaxPlayers > 0 && (double)Players / MaxPlayers >= 0.85
            ? ThemeBrushes.Resolve("Warn", "#E0BE83")
            : ThemeBrushes.Resolve("AccentInk", "#BCA0EE");
    
    public Geometry? FavoriteGeometry
    {
        get
        {
            if (Application.Current != null &&
                Application.Current.TryFindResource(IsFavorite ? "IconStarFilled" : "IconStarOutline", out var resource) &&
                resource is Geometry geom)
            {
                return geom;
            }
            return null;
        }
    }

    public string ConnectionStatus => IsDetailsLoading ? "Проверяем подключение…" :
        !string.IsNullOrEmpty(DetailsError) ? DetailsError : IsDetailsLoaded ? $"Сервер ответил за {PingDisplay}" : "Сведения из списка серверов";
    public string DisplayDescription => IsDetailsLoading && string.IsNullOrWhiteSpace(DetailedDescription)
        ? "Загружаем описание сервера…"
        : !string.IsNullOrWhiteSpace(DetailedDescription)
            ? DetailedDescription
            : !string.IsNullOrWhiteSpace(Description)
                ? Description
                : "Сервер не предоставил описание.";
    public string DisplayEngine => string.IsNullOrWhiteSpace(EngineVersion) ? "Версия движка не указана" : $"Robust {EngineVersion}";
    public string DisplayFork => string.IsNullOrWhiteSpace(ForkId) ? "Не указан" : ForkId;
    public string DisplayAuth => string.IsNullOrWhiteSpace(AuthMode) ? "Требования к аккаунту не указаны" : AuthMode;

    public string RoundDurationDisplay
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RoundStartTime)) return "Лобби";
            if (!DateTimeOffset.TryParse(RoundStartTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var start)) return "Идёт раунд";
            var elapsed = DateTimeOffset.UtcNow - start;
            if (elapsed.TotalSeconds < 0) return "Скоро старт";
            return elapsed.TotalHours >= 1 ? $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}" : $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
        }
    }

    public string RoundStartedAtDisplay => DateTimeOffset.TryParse(RoundStartTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var start)
        ? start.ToLocalTime().ToString("HH:mm") : "Ещё не начался";

    public bool HasTag(string tag) => Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));

    public List<string> BadgeTags => Tags.Select(tag =>
        tag.StartsWith("lang:", StringComparison.OrdinalIgnoreCase) ? tag[5..].ToUpperInvariant() :
        tag.StartsWith("rp:", StringComparison.OrdinalIgnoreCase) ? tag[3..].ToLowerInvariant() switch
        {
            "low" => "LRP", "med" => "MRP", "high" => "HRP", _ => tag[3..].ToUpperInvariant() + " RP"
        } : tag.Equals("18+", StringComparison.OrdinalIgnoreCase) ? "18+" : null)
        .Where(tag => tag != null).Select(tag => tag!).Distinct().Take(3).ToList();
}
