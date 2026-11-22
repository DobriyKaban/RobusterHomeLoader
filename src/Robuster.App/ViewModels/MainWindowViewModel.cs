using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Core.Auth;
using Robuster.Core.Hub;
using Robuster.Core.Paths;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;
using Robuster.Engine;
using Robuster.Extensibility;
using Robuster.Modding;
using Robuster.App.Services;
using Serilog;

namespace Robuster.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly HubApiClient _hubApi;
    private readonly AuthApiClient _authApi;
    private readonly AccountRepository _accountRepo;
    private readonly FavoriteRepository _favoriteRepo;
    private readonly HistoryRepository _historyRepo;
    private readonly CustomServerRepository _customServerRepo;
    private readonly ConfigRepository _configRepo;
    private readonly ProxySettingsService _proxySettings;
    private readonly EngineManager _engineManager;
    private readonly ContentManager _contentManager;
    private readonly GameLauncher _gameLauncher;
    private readonly ModManager _modManager;
    private readonly ResourcePackManager _packManager;
    private readonly PluginManager _pluginManager;
    private readonly ILogger _logger = Log.ForContext<MainWindowViewModel>();
    private Task _initialStateTask = Task.CompletedTask;
    private CancellationTokenSource? _launchCts;

    [ObservableProperty] private ObservableCollection<NavigationItemViewModel> _navigationItems = [];
    [ObservableProperty] private NavigationItemViewModel? _selectedNavigationItem;
    [ObservableProperty] private object? _currentPage;
    [ObservableProperty] private Account? _activeAccount;
    [ObservableProperty] private string _activeAccountDisplay = "Гость";
    [ObservableProperty] private string _accountRoleDisplay = "Вход не выполнен";
    [ObservableProperty] private string _accountInitial = "R";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanLaunch), nameof(StatusIcon), nameof(IsProgressIndeterminate))]
    private bool _isBusy;
    [ObservableProperty] private string _statusText = "Готов к подключению.";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsProgressIndeterminate))] private float _downloadProgress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanLaunch), nameof(StatusIcon))] private bool _isGameRunning;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusIcon), nameof(StatusBrush))] private bool _hasLaunchError;
    [ObservableProperty] private string? _lastServerAddress;

    public bool CanLaunch => !IsBusy && !IsGameRunning;
    public bool IsProgressIndeterminate => IsBusy && DownloadProgress <= 0;
    public string StatusIcon => HasLaunchError ? "alert" : IsGameRunning ? "play" : IsBusy ? "refresh" : "check";
    public Avalonia.Media.IBrush StatusBrush => Services.ThemeBrushes.Resolve(HasLaunchError ? "Danger" : "AccentInk", HasLaunchError ? "#E592AB" : "#BCA0EE");
    public AssistantViewModel Assistant { get; }

    public MainWindowViewModel(
        HubApiClient hubApi,
        AuthApiClient authApi,
        AccountRepository accountRepo,
        FavoriteRepository favoriteRepo,
        HistoryRepository historyRepo,
        CustomServerRepository customServerRepo,
        ConfigRepository configRepo,
        ProxySettingsService proxySettings,
        EngineManager engineManager,
        ContentManager contentManager,
        GameLauncher gameLauncher,
        ModManager modManager,
        ResourcePackManager packManager,
        PluginManager pluginManager,
        bool initializeState = true)
    {
        _hubApi = hubApi;
        _authApi = authApi;
        _accountRepo = accountRepo;
        _favoriteRepo = favoriteRepo;
        _historyRepo = historyRepo;
        _customServerRepo = customServerRepo;
        _configRepo = configRepo;
        _proxySettings = proxySettings;
        _engineManager = engineManager;
        _contentManager = contentManager;
        _gameLauncher = gameLauncher;
        _modManager = modManager;
        _packManager = packManager;
        _pluginManager = pluginManager;
        Assistant = new AssistantViewModel(configRepo);
        InitializeNavigation();
        Loc.Changed += ApplyNavigationLocalization;
        ApplyNavigationLocalization();
        if (initializeState) _initialStateTask = LoadInitialStateAsync();
    }

    private void ApplyNavigationLocalization()
    {
        if (NavigationItems.Count == 0) return;
        Set(0, "nav.home", "section.game");
        Set(1, "nav.servers", "section.game");
        Set(2, "nav.direct", "section.game");
        Set(3, "nav.packs", "section.style");
        Set(4, "nav.mods", "section.style");
        Set(5, "nav.accounts", "section.launcher");
        Set(6, "nav.tools", "section.launcher");
        Set(7, "nav.settings", "section.launcher");

        void Set(int index, string titleKey, string sectionKey)
        {
            if (NavigationItems.Count <= index) return;
            NavigationItems[index].Title = Loc.T(titleKey);
            NavigationItems[index].ShortTitle = index == 4 ? Loc.T("nav.mods.short") : null;
            NavigationItems[index].Section = Loc.T(sectionKey);
        }
    }

    private void InitializeNavigation()
    {
        NavigationItems =
        [
            new()
            {
                Id = "home", Title = Loc.T("nav.home"), IconKey = "IconRocket", IconName = "brand", Section = Loc.T("section.game"),
                PageFactory = () => new HomeViewModel(
                    _hubApi, _favoriteRepo, _historyRepo, _customServerRepo,
                    address => _ = LaunchServerAsync(address),
                    id => SelectNavigationItem(NavigationItems.FirstOrDefault(item => item.Id == id)))
            },
            new()
            {
                Id = "servers", Title = Loc.T("nav.servers"), IconKey = "IconServer", IconName = "server", Section = Loc.T("section.game"),
                PageFactory = () => new ServersViewModel(_hubApi, _favoriteRepo, address => _ = LaunchServerAsync(address))
            },
            new()
            {
                Id = "direct", Title = Loc.T("nav.direct"), IconKey = "IconDirectConnect", IconName = "connect",
                PageFactory = () => new DirectConnectViewModel(_hubApi, address => _ = LaunchServerAsync(address))
            },
            new()
            {
                Id = "packs", Title = Loc.T("nav.packs"), IconKey = "IconLayers", IconName = "layers", Section = Loc.T("section.style"),
                PageFactory = () => new ResourcePacksViewModel(_packManager)
            },
            new()
            {
                Id = "mods", Title = Loc.T("nav.mods"), ShortTitle = Loc.T("nav.mods.short"), IconKey = "IconPuzzle", IconName = "mods",
                PageFactory = () => new ModsViewModel(_modManager, config: _configRepo)
            },
            new()
            {
                Id = "accounts", Title = Loc.T("nav.accounts"), IconKey = "IconUser", IconName = "user", Section = Loc.T("section.launcher"),
                PageFactory = () => new AccountsViewModel(_authApi, _accountRepo, account =>
                {
                    ActiveAccount = account;
                    UpdateActiveAccountDisplay();
                })
            },
            new()
            {
                Id = "tools", Title = Loc.T("nav.tools"), ShortTitle = Loc.T("nav.tools.short"), IconKey = "IconTerminal", IconName = "terminal",
                Section = Loc.T("section.launcher"),
                PageFactory = () => new ToolsViewModel(_modManager, _proxySettings)
            },
            new()
            {
                Id = "settings", Title = Loc.T("nav.settings"), IconKey = "IconSettings", IconName = "settings",
                PageFactory = () => new SettingsViewModel(
                    config: _configRepo,
                    canClearCache: () => CanLaunch,
                    assistant: Assistant,
                    openAccounts: () => SelectNavigationItem(NavigationItems.FirstOrDefault(item => item.Id == "accounts")))
            }
        ];
        SelectNavigationItem(NavigationItems[0]);
    }

    [RelayCommand]
    public void SelectNavigationItem(NavigationItemViewModel? item)
    {
        if (item == null) return;
        try
        {
            foreach (var navigation in NavigationItems)
                navigation.IsSelected = navigation.Id == item.Id;
            SelectedNavigationItem = item;
            CurrentPage = item.CachedPage ??= item.PageFactory();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to open page {PageId}", item.Id);
            StatusText = $"Не удалось открыть «{item.Title}»: {ex.Message}";
            HasLaunchError = true;
        }
    }

    private async Task LoadInitialStateAsync()
    {
        try
        {
            ActiveAccount = await _accountRepo.GetActiveAccountAsync();
            UpdateActiveAccountDisplay();
            await Task.Run(() =>
            {
                _modManager.DiscoverMods(LauncherPaths.DirMods);
                ModEnabledState.Apply(_modManager, _configRepo);
                _packManager.DiscoverResourcePacks(LauncherPaths.DirResourcePacks);
            });
            await _pluginManager.DiscoverAndLoadPluginsAsync(LauncherPaths.DirPlugins);
            foreach (var pluginTab in _pluginManager.NavigationTabs)
            {
                NavigationItems.Add(new NavigationItemViewModel
                {
                    Id = pluginTab.Id,
                    Title = pluginTab.Title,
                    ShortTitle = pluginTab.Id == "store" ? "Каталог" : null,
                    IconKey = "IconStore",
                    IconName = "layers",
                    Section = NavigationItems.Any(item => item.Section == Loc.T("section.extensions")) ? "" : Loc.T("section.extensions"),
                    PageFactory = pluginTab.ViewFactory
                });
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed loading initial launcher state");
            StatusText = $"Не удалось загрузить данные лаунчера: {ex.Message}";
            HasLaunchError = true;
        }
    }

    private void UpdateActiveAccountDisplay()
    {
        ActiveAccountDisplay = ActiveAccount?.Username ?? "Гость";
        AccountRoleDisplay = ActiveAccount == null ? "Вход не выполнен" : ActiveAccount.IsGuest ? "Локальный профиль" : "Аккаунт SS14";
        AccountInitial = string.IsNullOrEmpty(ActiveAccount?.Username) ? "R" : char.ToUpperInvariant(ActiveAccount.Username[0]).ToString();
        _pluginManager.EventBus.Publish(new AccountChangedEvent(ActiveAccount?.UserId, ActiveAccount?.Username));
    }

    [RelayCommand]
    public void GoToAccount() => SelectNavigationItem(NavigationItems.FirstOrDefault(item => item.Id == "accounts"));

    [RelayCommand]
    public async Task LaunchServerAsync(string? serverAddress)
    {
        if (!CanLaunch || string.IsNullOrWhiteSpace(serverAddress)) return;
        serverAddress = serverAddress.Trim();
        await _initialStateTask;
        ModEnabledState.Apply(_modManager, _configRepo);
        _launchCts?.Dispose();
        _launchCts = new CancellationTokenSource();
        var token = _launchCts.Token;
        IsBusy = true;
        HasLaunchError = false;
        LastServerAddress = serverAddress;
        DownloadProgress = 0;
        try
        {
            StatusText = $"Получаем сведения о сервере {serverAddress}…";
            _logger.Information("Connecting to server {Address}", serverAddress);
            var (serverInfo, _) = await _hubApi.QueryServerInfoAsync(serverAddress, token);
            if (serverInfo?.Build == null)
            {
                StatusText = "Сервер не ответил. Проверьте адрес и подключение к сети.";
                HasLaunchError = true;
                return;
            }
            var build = serverInfo.Build;
            var engineVersion = build.EngineVersion;
            StatusText = $"Проверяем движок Robust {engineVersion}…";
            var (engineZip, engineSignature) = await _engineManager.EnsureEngineInstalledAsync(
                engineVersion,
                new Progress<float>(progress =>
                {
                    DownloadProgress = progress;
                    StatusText = $"Загружаем Robust {engineVersion}: {progress:P0}";
                }),
                token);
            DownloadProgress = 0;
            StatusText = "Загружаем файлы сервера…";
            if (string.IsNullOrEmpty(build.DownloadUrl) && string.IsNullOrEmpty(build.ManifestUrl))
            {
                var httpUri = HubApiClient.ParseSs14ToHttp(serverAddress);
                if (httpUri != null) build = build with { DownloadUrl = new Uri(httpUri, "client.zip").ToString() };
            }
            var (contentVersion, overlayZip) = await _contentManager.EnsureContentDownloadedAsync(
                build,
                new Progress<float>(progress =>
                {
                    DownloadProgress = progress;
                    StatusText = $"Загружаем файлы сервера: {progress:P0}";
                }),
                token);
            DownloadProgress = 0;
            StatusText = "Запускаем Space Station 14…";
            _pluginManager.EventBus.Publish(new GameStartingEvent(serverAddress, engineVersion, build.ForkId));
            var process = await _gameLauncher.LaunchGameAsync(
                engineZip, engineSignature, contentVersion, overlayZip, serverAddress, ActiveAccount,
                serverInfo, _modManager.Mods, _packManager.Packs, token);
            IsGameRunning = true;
            StatusText = "Space Station 14 запущена.";
            _ = _historyRepo.RecordAsync(serverAddress, serverAddress);
            _ = Task.Run(async () =>
            {
                await process.WaitForExitAsync();
                Dispatcher.UIThread.Post(() =>
                {
                    IsGameRunning = false;
                    HasLaunchError = process.ExitCode != 0;
                    StatusText = process.ExitCode == 0 ? "Игра закрыта. Можно подключиться снова." : $"Игра завершилась с кодом {process.ExitCode}. Подробности в журнале.";
                    _pluginManager.EventBus.Publish(new GameExitedEvent(process.ExitCode));
                });
            });
        }
        catch (OperationCanceledException)
        {
            _logger.Information("Launch cancelled by user");
            HasLaunchError = false;
            StatusText = "Подключение отменено.";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to launch game");
            HasLaunchError = true;
            StatusText = $"Не удалось запустить игру: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            DownloadProgress = 0;
        }
    }

    [RelayCommand]
    public void CancelLaunch()
    {
        if (!IsBusy) return;
        StatusText = "Отменяем подключение…";
        _launchCts?.Cancel();
    }
}
