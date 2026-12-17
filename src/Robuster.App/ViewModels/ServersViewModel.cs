using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Services;
using Robuster.Core.Hub;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;
using Serilog;

namespace Robuster.App.ViewModels;

public partial class ServersViewModel : ViewModelBase
{
    private readonly HubApiClient _hubApi;
    private readonly FavoriteRepository _favoriteRepo;
    private readonly Action<string> _onPlayServer;
    private readonly ProxySettingsService? _proxySettings;
    private readonly ILogger _logger = Log.ForContext<ServersViewModel>();
    private readonly List<ServerItemViewModel> _allServers = [];
    private bool _syncingChips;
    private DateTime _lastLoadAtUtc = DateTime.MinValue;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(2);

    [ObservableProperty] private ObservableCollection<FilterChipViewModel> _filterChips = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLoadingState), nameof(ShowEmptyState), nameof(ResultsSummary))]
    private ObservableCollection<ServerItemViewModel> _filteredServers = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters))] private string _searchQuery = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters), nameof(EmptyTitle), nameof(EmptyDescription))] private bool _showOnlyFavorites;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLoadingState), nameof(ShowEmptyState), nameof(TelemetrySummary))] private bool _isLoading;
    [ObservableProperty] private ServerItemViewModel? _selectedServer;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFilters))] private string _selectedFilterTag = "ALL";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TelemetrySummary))] private int _totalServersCount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TelemetrySummary))] private int _totalOnlinePlayers;
    [ObservableProperty] private string _copyFeedbackText = "";
    [ObservableProperty] private bool _showCopyFeedback;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadError), nameof(EmptyTitle), nameof(EmptyDescription))] private string? _loadError;

    public bool HasFilters => !string.IsNullOrWhiteSpace(SearchQuery) || ShowOnlyFavorites || SelectedFilterTag != "ALL";
    public bool HasLoadError => !string.IsNullOrEmpty(LoadError);
    public bool ShowLoadingState => IsLoading && FilteredServers.Count == 0;
    public bool ShowEmptyState => !IsLoading && FilteredServers.Count == 0;
    public string ResultsSummary => $"Показано серверов: {FilteredServers.Count}";
    public string TelemetrySummary => TotalServersCount > 0 ? $"Серверов: {TotalServersCount}. Игроков онлайн: {TotalOnlinePlayers:N0}." :
        IsLoading ? "Получаем список станций из хаба." : "Выберите станцию для следующей смены.";
    public string EmptyTitle => HasLoadError ? "Список недоступен" : ShowOnlyFavorites ? "В избранном пока пусто" : "Серверы не найдены";
    public string EmptyDescription => HasLoadError ? "Проверьте подключение к сети и повторите загрузку." : ShowOnlyFavorites ?
        "Нажмите на звезду рядом с сервером, чтобы сохранить его здесь." : "Попробуйте другое название или сбросьте фильтры.";

    public ServersViewModel(HubApiClient hubApi, FavoriteRepository favoriteRepo, Action<string> onPlayServer, ProxySettingsService? proxySettings = null)
    {
        _hubApi = hubApi;
        _favoriteRepo = favoriteRepo;
        _onPlayServer = onPlayServer;
        _proxySettings = proxySettings;
        _syncingChips = true;
        FilterChips =
        [
            new() { Tag = "ALL", Label = "Все", Parent = this, IsChecked = true },
            new() { Tag = "RU", Label = "Рус", Parent = this },
            new() { Tag = "EN", Label = "Eng", Parent = this },
            new() { Tag = "MRP", Label = "MRP", Parent = this },
            new() { Tag = "18+", Label = "18+", Parent = this }
        ];
        _syncingChips = false;
        _ = LoadServersAsync();
    }

    public void OnChipChanged(string tag, bool isChecked)
    {
        if (_syncingChips) return;
        if (isChecked) SetFilterTag(tag);
        else SyncFilterChips();
    }

    [RelayCommand]
    public async Task LoadServersAsync(bool force = false)
    {
        if (IsLoading) return;
        if (!force && _allServers.Count > 0 && DateTime.UtcNow - _lastLoadAtUtc < CacheLifetime)
        {
            ApplyFilter();
            return;
        }

        await LoadServersCoreAsync(force, allowProxyFallback: true);
    }

    private async Task LoadServersCoreAsync(bool force, bool allowProxyFallback)
    {
        IsLoading = true;
        LoadError = null;
        try
        {
            var serversTask = _hubApi.GetHubServersAsync();
            var favoritesTask = _favoriteRepo.GetAllFavoritesAsync();
            await Task.WhenAll(serversTask, favoritesTask);

            var servers = await serversTask;
            var favorites = new HashSet<string>((await favoritesTask).Select(f => f.Address), StringComparer.OrdinalIgnoreCase);

            _allServers.Clear();
            foreach (var server in servers)
                _allServers.Add(ServerItemViewModel.FromDisplayItem(server, favorites.Contains(server.Address)));

            _lastLoadAtUtc = DateTime.UtcNow;
            TotalServersCount = _allServers.Count;
            TotalOnlinePlayers = _allServers.Sum(s => s.Players);
            ApplyFilter();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load servers from hub");

            // A dead proxy kills every request. Drop it for this session and retry straight away,
            // instead of leaving the player staring at an empty list.
            if (allowProxyFallback && _proxySettings is { IsEnabled: true })
            {
                _logger.Warning("Retrying the server list without the proxy after a failure");
                _proxySettings.DisableForSession(HubApiClient.DescribeFailure(ex));
                LoadError = "Прокси не ответил, список серверов перечитывается напрямую.";
                await LoadServersCoreAsync(force: true, allowProxyFallback: false);
                return;
            }

            LoadError = HubApiClient.DescribeFailure(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void ResetFilters()
    {
        SearchQuery = "";
        ShowOnlyFavorites = false;
        SetFilterTag("ALL");
    }

    [RelayCommand]
    public Task ForceReloadServersAsync() => LoadServersAsync(force: true);

    [RelayCommand]
    public void SelectServer(ServerItemViewModel? server)
    {
        if (SelectedServer != null) SelectedServer.IsSelected = false;
        SelectedServer = server;
        if (SelectedServer != null)
        {
            SelectedServer.IsSelected = true;
            if (!SelectedServer.IsDetailsLoaded && !SelectedServer.IsDetailsLoading)
            {
                _ = QueryServerDetailsAsync(SelectedServer);
            }
        }
    }

    private void SyncFilterChips()
    {
        _syncingChips = true;
        foreach (var chip in FilterChips) chip.IsChecked = chip.Tag == SelectedFilterTag;
        _syncingChips = false;
    }

    [RelayCommand]
    public void SetFilterTag(string tag)
    {
        SelectedFilterTag = tag;
        SyncFilterChips();
        ApplyFilter();
    }

    private async Task QueryServerDetailsAsync(ServerItemViewModel server)
    {
        server.IsDetailsLoading = true;
        server.DetailsError = null;
        try
        {
            await ServerItemViewModel.LoadDetailsAsync(_hubApi, server);
        }
        finally
        {
            server.IsDetailsLoading = false;
        }
    }

    [RelayCommand]
    public async Task CopyAddressAsync(string? address)
    {
        var target = address ?? SelectedServer?.Address;
        if (string.IsNullOrWhiteSpace(target)) return;
        try
        {
            var success = await ClipboardHelper.SetTextAsync(target);
            if (success)
            {
                CopyFeedbackText = "Адрес скопирован";
                ShowCopyFeedback = true;
                await Task.Delay(2000);
                Dispatcher.UIThread.Post(() => ShowCopyFeedback = false);
            }
        }
        catch (Exception ex) { _logger.Debug(ex, "Failed to copy server address"); }
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnShowOnlyFavoritesChanged(bool value) => ApplyFilter();

    private static readonly Dictionary<string, Func<ServerItemViewModel, bool>> TagFilters =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["RU"] = s => s.HasTag("lang:ru"),
            ["EN"] = s => s.HasTag("lang:en"),
            ["MRP"] = s => s.Tags.Any(tag => tag.Equals("rp:med", StringComparison.OrdinalIgnoreCase) || tag.Equals("mrp", StringComparison.OrdinalIgnoreCase)),
            ["18+"] = s => s.HasTag("18+")
        };

    private void ApplyFilter()
    {
        var query = SearchQuery.Trim();
        var filtered = _allServers.AsEnumerable();
        if (ShowOnlyFavorites) filtered = filtered.Where(server => server.IsFavorite);
        if (TagFilters.TryGetValue(SelectedFilterTag, out var tagFilter))
            filtered = filtered.Where(tagFilter);
        if (query.Length > 0)
        {
            filtered = filtered.Where(server => server.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                server.Address.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (server.Map?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (server.GameMode?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                server.Tags.Any(tag => tag.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }
        FilteredServers = new ObservableCollection<ServerItemViewModel>(filtered.OrderByDescending(server => server.IsFavorite).ThenByDescending(server => server.Players));
        if (SelectedServer == null || !FilteredServers.Contains(SelectedServer)) SelectServer(FilteredServers.FirstOrDefault());
    }

    [RelayCommand]
    public async Task ToggleFavoriteAsync(ServerItemViewModel? server)
    {
        if (server == null) return;
        try
        {
            if (server.IsFavorite) await _favoriteRepo.RemoveFavoriteAsync(server.Address);
            else await _favoriteRepo.AddFavoriteAsync(server.Address, server.Name);
            server.IsFavorite = !server.IsFavorite;
            ApplyFilter();
        }
        catch (Exception ex) { LoadError = $"Не удалось сохранить избранное: {ex.Message}"; }
    }

    [RelayCommand]
    public void PlayServer(ServerItemViewModel? server)
    {
        var target = server ?? SelectedServer;
        if (target == null || string.IsNullOrWhiteSpace(target.Address)) return;
        SelectServer(target);
        _onPlayServer(target.Address);
    }
}
