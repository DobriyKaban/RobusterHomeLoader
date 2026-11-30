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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusIcon))] private int _runningGameCount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusIcon), nameof(StatusBrush))] private bool _hasLaunchError;
    [ObservableProperty] private string? _lastServerAddress;
    private bool _isSwitchingPage;

    public bool CanLaunch => !IsBusy;
    public bool IsGameRunning => RunningGameCount > 0;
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
                    _ = UpdateActiveAccountDisplayAsync();
                })
            },
            new()
            {
                Id = "tools", Title = Loc.T("nav.tools"), ShortTitle = Loc.T("nav.tools.short"), IconKey = "IconTerminal", IconName = "terminal",
                Section = Loc.T("section.launcher"),
                PageFactory = () => new ToolsViewModel(_modManager, _proxySettings, _accountRepo, _authApi)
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
        if (item == null || _isSwitchingPage) return;
        _isSwitchingPage = true;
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
        finally
        {
            _isSwitchingPage = false;
        }
    }

    private async Task LoadInitialStateAsync()
    {
        try
        {
            ActiveAccount = await _accountRepo.GetActiveAccountAsync();

            // Step 1: Auto-import accounts from official SS14 launcher
            try
            {
                var imported = await LauncherMigrationService.ImportAccountsAsync(_accountRepo);
                if (imported > 0)
                {
                    _logger.Information("Auto-imported {Count} account(s) from official SS14 launcher.", imported);
                    ActiveAccount = await _accountRepo.GetActiveAccountAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Auto-import from official launcher failed. This is normal on first ever launch.");
            }

            // Step 2: Fallback — if no active account but accounts exist, activate the most recent one
            if (ActiveAccount == null)
            {
                var allAccounts = await _accountRepo.GetAllAccountsAsync();
                if (allAccounts.Count > 0)
                {
                    var first = allAccounts.MaxBy(a => a.CreatedAt) ?? allAccounts[0];
                    await _accountRepo.SetActiveAccountAsync(first.UserId);
                    ActiveAccount = first with { IsActive = true };
                    _logger.Information("No active account found. Auto-activated {Username}.", first.Username);
                }
            }

            // Step 3: Auto-refresh token on startup (no password needed)
            if (ActiveAccount is { IsGuest: false, Token: not null and not "" })
            {
                var refreshResult = await _authApi.RefreshTokenAsync(ActiveAccount);
                if (refreshResult.Success && refreshResult.Account != null)
                {
                    await _accountRepo.SaveAccountAsync(refreshResult.Account);
                    ActiveAccount = refreshResult.Account;
                    _logger.Information("Auth token auto-refreshed on startup for {Username}", ActiveAccount.Username);
                }
                else
                {
                    _logger.Warning("Token refresh failed on startup for {Username}. User may need to re-login.", ActiveAccount.Username);
                }
            }

            await UpdateActiveAccountDisplayAsync();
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

    /// <summary>Shows the profile's connection-order number (1, 2, …); falls back to the name initial.</summary>
    private async Task<string> ResolveAccountInitialAsync()
    {
        if (ActiveAccount == null) return "R";
        try
        {
            var number = await _accountRepo.GetAccountNumberAsync(ActiveAccount.UserId);
            if (number > 0) return number.ToString();
        }
        catch
        {
            // fall through to initial
        }
        return string.IsNullOrEmpty(ActiveAccount.Username) ? "R" : char.ToUpperInvariant(ActiveAccount.Username[0]).ToString();
    }

    private async Task UpdateActiveAccountDisplayAsync()
    {
        ActiveAccountDisplay = ActiveAccount?.Username ?? "Гость";
        AccountRoleDisplay = ActiveAccount == null ? "Вход не выполнен" : ActiveAccount.IsGuest ? "Локальный профиль" : "Аккаунт SS14";
        AccountInitial = await ResolveAccountInitialAsync();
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

        // Refresh auth token before launching (pre-emptive)
        if (ActiveAccount is { IsGuest: false, Token: not null and not "" })
        {
            StatusText = "Обновляем токен авторизации…";

            // Try refresh first
            var refreshResult = await _authApi.RefreshTokenAsync(ActiveAccount);
            if (refreshResult.Success && refreshResult.Account != null)
            {
                await _accountRepo.SaveAccountAsync(refreshResult.Account);
                ActiveAccount = refreshResult.Account;
                await UpdateActiveAccountDisplayAsync();
                _logger.Information("Auth token refreshed successfully.");
            }
            else if (ActiveAccount.Status == AccountStatus.NeedReauth)
            {
                // Token expired — try re-auth with saved password
                if (!string.IsNullOrEmpty(ActiveAccount.SavedPassword))
                {
                    StatusText = "Токен истёк, пробуем перелогиниться…";
                    var reauthResult = await _authApi.AuthenticateAsync(ActiveAccount.Username, ActiveAccount.SavedPassword);
                    if (reauthResult.Success && reauthResult.Account != null)
                    {
                        var reauthed = reauthResult.Account with { SavedPassword = ActiveAccount.SavedPassword };
                        await _accountRepo.SaveAccountAsync(reauthed);
                        ActiveAccount = reauthed;
                        await UpdateActiveAccountDisplayAsync();
                        _logger.Information("Re-authenticated successfully with saved password for {Username}", ActiveAccount.Username);
                    }
                    else
                    {
                        StatusText = "Не удалось автоматически перелогиниться. Войдите в аккаунт заново на странице «Аккаунты».";
                        HasLaunchError = true;
                        IsBusy = false;
                        return;
                    }
                }
                else
                {
                    StatusText = "Срок действия токена истёк. Войдите в аккаунт заново на странице «Аккаунты».";
                    HasLaunchError = true;
                    IsBusy = false;
                    return;
                }
            }
        }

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
            RunningGameCount++;
            StatusText = RunningGameCount > 1
                ? $"Space Station 14 запущена. Запущено игр: {RunningGameCount}."
                : "Space Station 14 запущена.";
            _ = _historyRepo.RecordAsync(serverAddress, serverAddress);
            _ = Task.Run(async () =>
            {
                await process.WaitForExitAsync();
                Dispatcher.UIThread.Post(() =>
                {
                    RunningGameCount = Math.Max(0, RunningGameCount - 1);
                    HasLaunchError = process.ExitCode != 0;
                    if (RunningGameCount == 0)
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
