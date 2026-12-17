using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Services;
using Robuster.Core.Hub;
using Robuster.Core.Storage;
using Serilog;

namespace Robuster.App.ViewModels;

public partial class HistoryItemViewModel : ObservableObject
{
    public required string Address { get; init; }
    public required DateTimeOffset LastConnected { get; init; }
    [ObservableProperty] private string _displayName = "";
    [ObservableProperty] private bool _isSelected;
    public string TimeAgoDisplay => TimeFormat.TimeAgo(LastConnected);
}

public partial class CustomServerItemViewModel : ObservableObject
{
    public required string Name { get; init; }
    public required string Address { get; init; }
    [ObservableProperty] private bool _isSelected;
}

public partial class HomeViewModel : ViewModelBase
{
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromMinutes(2);

    private readonly HubApiClient _hubApi;
    private readonly FavoriteRepository _favoriteRepo;
    private readonly HistoryRepository _historyRepo;
    private readonly CustomServerRepository _customServerRepo;
    private readonly Action<string> _onPlayServer;
    private readonly Action<string> _onNavigate;
    private readonly ILogger _logger = Log.ForContext<HomeViewModel>();
    private readonly DispatcherTimer _autoRefreshTimer;
    private List<ServerDisplayItem> _knownServers = [];

    [ObservableProperty] private ObservableCollection<ServerItemViewModel> _favoriteServers = [];
    [ObservableProperty] private ObservableCollection<HistoryItemViewModel> _recentServers = [];
    [ObservableProperty] private ObservableCollection<CustomServerItemViewModel> _customServers = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLoadingState), nameof(ShowEmptyState))] private bool _isLoading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string? _loadError;
    [ObservableProperty] private string _newServerName = "";
    [ObservableProperty] private string _newServerAddress = "";
    [ObservableProperty] private string? _customServerError;

    public DirectConnectViewModel QuickConnect { get; }

    public bool HasError => !string.IsNullOrEmpty(LoadError);
    public bool ShowLoadingState => IsLoading && FavoriteServers.Count == 0;
    public bool ShowEmptyState => !IsLoading && FavoriteServers.Count == 0;

    public HomeViewModel(
        HubApiClient hubApi,
        FavoriteRepository favoriteRepo,
        HistoryRepository historyRepo,
        CustomServerRepository customServerRepo,
        Action<string> onPlayServer,
        Action<string> onNavigate)
    {
        _hubApi = hubApi;
        _favoriteRepo = favoriteRepo;
        _historyRepo = historyRepo;
        _customServerRepo = customServerRepo;
        _onPlayServer = onPlayServer;
        _onNavigate = onNavigate;
        QuickConnect = new DirectConnectViewModel(hubApi, onPlayServer);
        _ = LoadFavoritesAsync();
        _ = LoadHistoryAsync();
        _ = LoadCustomServersAsync();

        _autoRefreshTimer = new DispatcherTimer(AutoRefreshInterval, DispatcherPriority.Background, (_, _) => _ = AutoRefreshAsync());
        _autoRefreshTimer.Start();
    }

    [RelayCommand]
    public async Task LoadFavoritesAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        LoadError = null;
        try
        {
            // Favorites and custom servers live in the local database. The hub only decorates them
            // with live player counts, so an unreachable hub must not empty the whole panel.
            var favorites = await _favoriteRepo.GetAllFavoritesAsync();
            var customs = await _customServerRepo.GetAllAsync();

            List<ServerDisplayItem> servers = [];
            try
            {
                servers = await _hubApi.GetHubServersAsync();
                _knownServers = servers;
            }
            catch (Exception ex)
            {
                // _knownServers keeps its previous content on purpose: the stored names are the only
                // thing that can label a favourite when the hub did not answer.
                _logger.Warning(ex, "Hub unavailable while loading home favorites");
                LoadError = "Хаб сейчас недоступен — показаны сохранённые станции без онлайн-статистики.";
            }

            var live = servers
                .GroupBy(server => server.Address, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            var favoriteItems = new List<ServerItemViewModel>();
            foreach (var favorite in favorites)
            {
                // Online: take the hub's live counts. Offline: the saved row is all we have, and it
                // still has to appear, otherwise the panel looks empty and the player thinks the
                // favourites were lost.
                if (live.TryGetValue(favorite.Address, out var entry))
                {
                    favoriteItems.Add(ServerItemViewModel.FromDisplayItem(entry, true));
                    continue;
                }

                favoriteItems.Add(new ServerItemViewModel
                {
                    Address = favorite.Address,
                    Name = string.IsNullOrWhiteSpace(favorite.Name) ? favorite.Address : favorite.Name,
                    Tags = [],
                    IsFavorite = true
                });
            }

            var shown = favoriteItems.Select(item => item.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var custom in customs.Where(custom => !shown.Contains(custom.Address)))
            {
                favoriteItems.Add(new ServerItemViewModel
                {
                    Address = custom.Address,
                    Name = custom.Name,
                    Tags = [],
                    IsFavorite = true,
                    IsCustom = true
                });
            }

            FavoriteServers = new ObservableCollection<ServerItemViewModel>(favoriteItems);

            await LoadHistoryAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load favorite servers on home");
            LoadError = "Не удалось загрузить избранные серверы.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task LoadHistoryAsync()
    {
        try
        {
            var entries = await _historyRepo.GetRecentAsync(6);
            RecentServers = new ObservableCollection<HistoryItemViewModel>(
                entries.Select(entry => new HistoryItemViewModel
                {
                    Address = entry.Address,
                    LastConnected = entry.LastConnected,
                    DisplayName = ResolveName(entry.Address, entry.Name)
                }));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load recent servers on home");
        }
    }

    private string ResolveName(string address, string fallback)
    {
        var known = _knownServers.FirstOrDefault(server => server.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
        return known?.Name ?? fallback;
    }

    public async Task LoadCustomServersAsync()
    {
        try
        {
            var servers = await _customServerRepo.GetAllAsync();
            CustomServers = new ObservableCollection<CustomServerItemViewModel>(
                servers.Select(server => new CustomServerItemViewModel
                {
                    Name = server.Name,
                    Address = server.Address,
                    IsSelected = false
                }));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load custom servers on home");
        }
    }

    private async Task AutoRefreshAsync()
    {
        if (IsLoading || FavoriteServers.Any(server => server.IsDetailsOpen)) return;
        await LoadFavoritesAsync();
        await LoadCustomServersAsync();
    }

    [RelayCommand]
    public async Task ToggleServerDetailsAsync(ServerItemViewModel? server)
    {
        if (server == null) return;
        server.IsDetailsOpen = !server.IsDetailsOpen;
        if (!server.IsDetailsOpen) return;

        foreach (var other in FavoriteServers.Where(other => other != server && other.IsDetailsOpen))
            other.IsDetailsOpen = false;

        await ServerItemViewModel.LoadDetailsAsync(_hubApi, server);
    }

    [RelayCommand]
    public void PlayFavorite(ServerItemViewModel? server)
    {
        if (server != null) _onPlayServer(server.Address);
    }

    [RelayCommand]
    public void PlayHistory(HistoryItemViewModel? entry)
    {
        if (entry != null) _onPlayServer(entry.Address);
    }

    [RelayCommand]
    public void PlayCustomServer(CustomServerItemViewModel? server)
    {
        if (server != null) _onPlayServer(server.Address);
    }

    [RelayCommand]
    public async Task RemoveFavoriteAsync(ServerItemViewModel? server)
    {
        if (server == null) return;
        try
        {
            if (server.IsCustom)
                await _customServerRepo.RemoveAsync(server.Address);
            else
                await _favoriteRepo.RemoveFavoriteAsync(server.Address);
            await LoadFavoritesAsync();
            await LoadCustomServersAsync();
        }
        catch (Exception ex)
        {
            LoadError = $"Не удалось убрать из избранного: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task AddFavoriteAsync(object? server)
    {
        var (address, name) = server switch
        {
            ServerItemViewModel s => (s.Address, s.Name),
            CustomServerItemViewModel c => (c.Address, c.Name),
            _ => (null, null)
        };
        if (string.IsNullOrWhiteSpace(address)) return;
        try
        {
            await _favoriteRepo.AddFavoriteAsync(address, string.IsNullOrWhiteSpace(name) ? address : name);
            await LoadFavoritesAsync();
            await LoadCustomServersAsync();
        }
        catch (Exception ex)
        {
            LoadError = $"Не удалось добавить в избранное: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task AddCustomServerAsync()
    {
        CustomServerError = null;
        var address = NewServerAddress.Trim();
        var name = string.IsNullOrWhiteSpace(NewServerName) ? address : NewServerName.Trim();

        if (HubApiClient.ParseSs14ToHttp(address) == null)
        {
            CustomServerError = Loc.T("home.customBadAddress");
            return;
        }
        if (CustomServers.Any(server => server.Address.Equals(address, StringComparison.OrdinalIgnoreCase)))
        {
            CustomServerError = Loc.T("home.customDuplicate");
            return;
        }

        try
        {
            await _customServerRepo.AddAsync(name, address);
            NewServerName = "";
            NewServerAddress = "";
            await LoadCustomServersAsync();
            await LoadFavoritesAsync();
        }
        catch (Exception ex)
        {
            CustomServerError = ex.Message;
        }
    }

    [RelayCommand]
    public async Task RemoveCustomServerAsync(CustomServerItemViewModel? server)
    {
        if (server == null) return;
        try
        {
            await _customServerRepo.RemoveAsync(server.Address);
            await LoadCustomServersAsync();
        }
        catch (Exception ex)
        {
            CustomServerError = ex.Message;
        }
    }

    [RelayCommand]
    public void GoToServers() => _onNavigate("servers");
}
