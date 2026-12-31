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
    private readonly AddonManager _addonManager;
    private readonly RuntimeInjectorService _runtimeInjector;
    private readonly LauncherShell _shell;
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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanLaunch), nameof(StatusIcon), nameof(IsProgressIndeterminate), nameof(ActiveStationSub), nameof(DownloadProgressLabel))]
    private bool _isBusy;
    [ObservableProperty] private string _statusText = "Готов к подключению.";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsProgressIndeterminate), nameof(DownloadProgressPercent), nameof(DownloadProgressLabel))] private float _downloadProgress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusIcon), nameof(IsGameRunning), nameof(ActiveStationSub), nameof(ShellStatusSummary))] private int _runningGameCount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusIcon), nameof(StatusBrush))] private bool _hasLaunchError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLastServer), nameof(ActiveStationName))] private string? _lastServerAddress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSidebarMode), nameof(IsHorizontalNavMode))] private NavPanelPosition _navPosition = NavPanelPosition.Left;
    private bool _isSwitchingPage;

    internal IEventBus? EventBus => _addonManager?.EventBus;

    public bool CanLaunch => !IsBusy;
    public bool IsGameRunning => RunningGameCount > 0;
    public bool IsProgressIndeterminate => IsBusy && DownloadProgress <= 0;
    public bool IsSidebarMode => NavPosition is NavPanelPosition.Left or NavPanelPosition.Right;
    public bool IsHorizontalNavMode => !IsSidebarMode;
    public bool HasLastServer => !string.IsNullOrWhiteSpace(LastServerAddress);
    public string ActiveStationName => string.IsNullOrWhiteSpace(LastServerAddress) ? "Станция не выбрана" : LastServerAddress;
    public string ActiveStationSub => IsGameRunning ? $"Запущено игр: {RunningGameCount}" : IsBusy ? "Подготовка к запуску" : "Нажмите, чтобы выбрать";
    public string ShellStatusSummary => IsGameRunning ? $"Игра запущена ({RunningGameCount})" : IsBusy ? "Выполняется задача…" : "Система в норме";
    public double DownloadProgressPercent => Math.Clamp(DownloadProgress * 100.0, 0, 100);
    public string DownloadProgressLabel => IsProgressIndeterminate ? "..." : $"{DownloadProgressPercent:0}%";
    public string LauncherVersionLabel => Robuster.Core.Constants.LauncherVersion;
    public string PlatformTag => OperatingSystem.IsWindows() ? "WIN" : OperatingSystem.IsMacOS() ? "OSX" : "LIN";
    public string PageTitleDisplay => SelectedNavigationItem?.Title ?? Loc.T("nav.home");
    public string SectionCode => SelectedNavigationItem?.Id switch
    {
        "home" => "SECTION 01",
        "servers" => "SECTION 02",
        "direct" => "SECTION 03",
        "mods" => "SECTION 04",
        "accounts" => "SECTION 05",
        "tools" => "SECTION 06",
        "console" => "SECTION 07",
        "settings" => "SECTION 08",
        _ => "EXTENSION"
    };
    public string StatusIcon => HasLaunchError ? "alert" : IsGameRunning ? "play" : IsBusy ? "refresh" : "check";
    public Avalonia.Media.IBrush StatusBrush => Services.ThemeBrushes.Resolve(HasLaunchError ? "Danger" : "AccentInk", HasLaunchError ? "#E592AB" : "#8CF5E4");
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
        AddonManager addonManager,
        LauncherShell? shell = null,
        bool initializeState = true,
        RuntimeInjectorService? runtimeInjector = null)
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
        _addonManager = addonManager;
        _runtimeInjector = runtimeInjector ?? new RuntimeInjectorService();
        _addonManager.Changed += OnAddonsChanged;
        _shell = shell ?? new LauncherShell(new ConfigRepository(new DatabaseService()));
        _shell.Attach(this);
        NavPosition = _shell.Position;
        if (Avalonia.Application.Current?.Resources.ContainsKey("home.title") != true)
            Loc.ApplyToResources();
        Assistant = new AssistantViewModel(configRepo);
        InitializeNavigation();
        Loc.Changed += ApplyNavigationLocalization;
        ApplyNavigationLocalization();
        if (initializeState) _initialStateTask = LoadInitialStateAsync();
    }

    private static readonly (string Id, string TitleKey, string SectionKey, bool HasShortTitle)[] BuiltInTabs =
    [
        ("home", "nav.home", "section.game", false),
        ("servers", "nav.servers", "section.game", false),
        ("direct", "nav.direct", "section.game", false),
        ("mods", "nav.mods", "section.style", true),
        ("accounts", "nav.accounts", "section.launcher", false),
        ("tools", "nav.tools", "section.launcher", true),
        ("console", "nav.console", "section.launcher", false),
        ("settings", "nav.settings", "section.launcher", false)
    ];

    private void ApplyNavigationLocalization()
    {
        foreach (var (id, titleKey, sectionKey, hasShortTitle) in BuiltInTabs)
        {
            var item = NavigationItems.FirstOrDefault(navigation => navigation.Id == id);
            if (item == null) continue;
            item.Title = Loc.T(titleKey);
            item.ShortTitle = hasShortTitle ? Loc.T(titleKey + ".short") : null;
            item.Section = Loc.T(sectionKey);
        }
        OnPropertyChanged(nameof(PageTitleDisplay));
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
                Id = "mods", Title = Loc.T("nav.mods"), ShortTitle = Loc.T("nav.mods.short"), IconKey = "IconPuzzle", IconName = "mods",
                Section = Loc.T("section.style"),
                PageFactory = () => new ModsHubViewModel(_modManager, _packManager, _addonManager, _configRepo, injector: _runtimeInjector)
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
                Id = "tools", Title = Loc.T("nav.tools"), ShortTitle = Loc.T("nav.tools.short"), IconKey = "IconTerminal", IconName = "layers",
                Section = Loc.T("section.launcher"),
                PageFactory = () => new ToolsViewModel(_modManager, _proxySettings, _accountRepo, _authApi, _addonManager, () =>
                {
                    _packManager.DiscoverResourcePacks(LauncherPaths.DirResourcePacks);
                    ResourcePackStateStore.Apply(_packManager, _configRepo);
                    var modsNav = NavigationItems.FirstOrDefault(nav => nav.Id == "mods");
                    if (modsNav?.CachedPage is ModsHubViewModel modsHub)
                        modsHub.Packs.RefreshPacks();
                    RefreshNavBadges();
                })
            },
            new()
            {
                Id = "console", Title = Loc.T("nav.console"), IconKey = "IconTerminal", IconName = "terminal",
                Section = Loc.T("section.launcher"),
                PageFactory = () => new ConsoleViewModel(_proxySettings, _modManager, _addonManager, () => IsBusy, () => RunningGameCount)
            },
            new()
            {
                Id = "settings", Title = Loc.T("nav.settings"), IconKey = "IconSettings", IconName = "settings",
                PageFactory = () => new SettingsViewModel(
                    config: _configRepo,
                    canClearCache: () => CanLaunch,
                    assistant: Assistant,
                    openAccounts: () => SelectNavigationItem(NavigationItems.FirstOrDefault(item => item.Id == "accounts")),
                    addons: _addonManager,
                    openAddonSection: OpenAddonSectionPage,
                    accounts: _accountRepo,
                    getActiveAccount: () => ActiveAccount,
                    setActiveAccount: account => ActiveAccount = account)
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
            OnPropertyChanged(nameof(PageTitleDisplay));
            OnPropertyChanged(nameof(SectionCode));
            var page = item.CachedPage ??= item.PageFactory();
            if (page is ConsoleViewModel console) console.RefreshRuntimeStats();
            if (page is ModsHubViewModel modsHub) modsHub.Patches.RefreshProcesses();
            CurrentPage = item.Decorator != null ? item.Decorator(page) : page;
            RefreshNavBadges();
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

            if (ActiveAccount == null)
            {
                var allAccounts = await _accountRepo.GetAllAccountsAsync();
                if (allAccounts.Count > 0)
                {
                    var first = allAccounts.MaxBy(a => a.CreatedAt) ?? allAccounts[0];
                    await _accountRepo.SetActiveAccountAsync(first.UserId);
                    ActiveAccount = first with { IsActive = true };
                    _logger.Information("No active account found. Auto-activated {Username}.", ActiveAccount.Username);
                }
            }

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
                ResourcePackStateStore.Apply(_packManager, _configRepo);
            });
            await _addonManager.DiscoverAndLoadAddonsAsync(LauncherPaths.DirAddons);
            RefreshAddonContributions();
            RefreshNavBadges();
            ApplyNavOrder(_shell.TabOrder);
            _shell.PublishLayout(this);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed loading initial launcher state");
            StatusText = $"Не удалось загрузить данные лаунчера: {ex.Message}";
            HasLaunchError = true;
        }
    }

    private async Task<string> ResolveAccountInitialAsync()
    {
        if (ActiveAccount == null) return "R";
        try
        {
            var number = await _accountRepo.GetAccountNumberAsync(ActiveAccount.UserId);
            if (number > 0) return number.ToString();
        }
        catch { }
        return string.IsNullOrEmpty(ActiveAccount.Username) ? "R" : char.ToUpperInvariant(ActiveAccount.Username[0]).ToString();
    }

    private async Task UpdateActiveAccountDisplayAsync()
    {
        ActiveAccountDisplay = ActiveAccount?.Username ?? "Гость";
        AccountRoleDisplay = ActiveAccount == null ? "Вход не выполнен" : ActiveAccount.IsGuest ? "Локальный профиль" : "Аккаунт SS14";
        AccountInitial = await ResolveAccountInitialAsync();
        _addonManager.EventBus.Publish(new AccountChangedEvent(ActiveAccount?.UserId, ActiveAccount?.Username));
    }

    public Task ShutdownAddonsAsync() => _addonManager.ShutdownAsync();

    internal void OnShellPositionChanged(NavPanelPosition position)
    {
        NavPosition = position;
        _addonManager.EventBus.Publish(new NavLayoutChangedEvent(position, [.. NavigationItems.Select(item => item.Id)]));
    }

    public void MoveNavigationTab(string tabId, int newIndex)
    {
        var oldIndex = -1;
        for (var i = 0; i < NavigationItems.Count; i++)
            if (string.Equals(NavigationItems[i].Id, tabId, StringComparison.OrdinalIgnoreCase)) { oldIndex = i; break; }
        if (oldIndex < 0) return;

        newIndex = Math.Clamp(newIndex, 0, NavigationItems.Count - 1);
        if (oldIndex == newIndex) return;

        var item = NavigationItems[oldIndex];
        NavigationItems.RemoveAt(oldIndex);
        NavigationItems.Insert(Math.Min(newIndex, NavigationItems.Count), item);
        _shell.SaveOrder([.. NavigationItems.Select(nav => nav.Id)]);
        _addonManager.EventBus.Publish(new NavLayoutChangedEvent(NavPosition, [.. NavigationItems.Select(nav => nav.Id)]));
    }

    private void ApplyNavOrder(IReadOnlyList<string> savedOrder)
    {
        if (savedOrder.Count == 0) return;
        var known = NavigationItems
            .Where(item => savedOrder.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
            .OrderBy(item => IndexOfIgnoreCase(savedOrder, item.Id))
            .ToList();
        if (known.Count != NavigationItems.Count) return;

        for (var i = 0; i < known.Count; i++)
        {
            var current = NavigationItems[i];
            if (!ReferenceEquals(current, known[i]))
            {
                NavigationItems.Remove(known[i]);
                NavigationItems.Insert(i, known[i]);
            }
        }
    }

    private static int IndexOfIgnoreCase(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    internal void ApplyAddonDecorators()
    {
        foreach (var (tabId, decorator) in _addonManager.NavigationDecorators)
        {
            var nav = NavigationItems.FirstOrDefault(item => string.Equals(item.Id, tabId, StringComparison.OrdinalIgnoreCase));
            if (nav == null) continue;
            nav.Decorator = decorator;
            DropPage(nav);
        }

        if (SelectedNavigationItem?.Decorator != null)
            SelectNavigationItem(SelectedNavigationItem);
    }

    private void OpenAddonSectionPage(string id)
    {
        var section = _addonManager.SettingsSections.FirstOrDefault(s => s.Id == id);
        if (section == null) return;
        try { CurrentPage = section.ViewFactory(); }
        catch (Exception ex)
        {
            _logger.Error(ex, "Addon settings section {Id} failed to open", id);
            Fail($"Не удалось открыть раздел дополнения: {ex.Message}");
        }
    }

    private readonly HashSet<string> _addonNavItemIds = new(StringComparer.OrdinalIgnoreCase);

    private void OnAddonsChanged()
    {
        if (Dispatcher.UIThread.CheckAccess()) RefreshAddonContributions();
        else Dispatcher.UIThread.Post(RefreshAddonContributions);
    }

    private void RefreshAddonContributions()
    {
        var removedOpenTab = false;
        for (var i = NavigationItems.Count - 1; i >= 0; i--)
        {
            var item = NavigationItems[i];
            if (!_addonNavItemIds.Contains(item.Id)) continue;
            removedOpenTab |= ReferenceEquals(SelectedNavigationItem, item);
            NavigationItems.RemoveAt(i);
        }
        _addonNavItemIds.Clear();

        foreach (var item in NavigationItems)
        {
            if (item.Decorator == null) continue;
            item.Decorator = null;
            DropPage(item);
        }

        ThemeManager.RegisterExternalThemes(_addonManager.Themes);

        foreach (var addonTab in _addonManager.NavigationTabs.OrderBy(tab => tab.Order))
        {
            if (_addonNavItemIds.Contains(addonTab.Id)
                || NavigationItems.Any(item => string.Equals(item.Id, addonTab.Id, StringComparison.OrdinalIgnoreCase))) continue;

            NavigationItems.Add(new NavigationItemViewModel
            {
                Id = addonTab.Id,
                Title = addonTab.Title,
                IconName = addonTab.IconName,
                Section = _addonNavItemIds.Count == 0 ? Loc.T("section.extensions") : "",
                PageFactory = addonTab.ViewFactory
            });
            _addonNavItemIds.Add(addonTab.Id);
        }

        ApplyAddonDecorators();
        InvalidatePage("settings");
        InvalidatePage("tools");
        ApplyNavOrder(_shell.TabOrder);

        if (removedOpenTab) SelectNavigationItem(NavigationItems.FirstOrDefault(item => item.Id == "home"));
        else if (SelectedNavigationItem is { CachedPage: null }) SelectNavigationItem(SelectedNavigationItem);
    }

    private void InvalidatePage(string id)
    {
        var item = NavigationItems.FirstOrDefault(navigation => navigation.Id == id);
        if (item != null) DropPage(item);
    }

    private static void DropPage(NavigationItemViewModel item)
    {
        if (item.CachedPage is IDisposable disposable) disposable.Dispose();
        item.CachedPage = null;
    }

    [RelayCommand]
    public void GoToAccount() => SelectNavigationItem(NavigationItems.FirstOrDefault(item => item.Id == "accounts"));

    [RelayCommand]
    public void GoToServers() => SelectNavigationItem(NavigationItems.FirstOrDefault(item => item.Id == "servers"));

    [RelayCommand]
    public void OpenModsSubTab(string? subTab)
    {
        var item = NavigationItems.FirstOrDefault(nav => nav.Id == "mods");
        if (item == null) return;
        SelectNavigationItem(item);
        if (item.CachedPage is ModsHubViewModel hub && int.TryParse(subTab, out var index))
            hub.SelectedSubTab = index;
    }

    public void RefreshNavBadges()
    {
        var modsTab = NavigationItems.FirstOrDefault(nav => nav.Id == "mods");
        if (modsTab != null)
        {
            var count = _modManager.Mods.Count(m => m.IsEnabled) + _packManager.Packs.Count(p => p.IsEnabled) + _addonManager.Addons.Count;
            modsTab.BadgeText = count > 0 ? count.ToString() : null;
            modsTab.IsAccentBadge = count > 0;
        }
    }

    [RelayCommand]
    public async Task LaunchServerAsync(string? serverAddress)
    {
        if (!CanLaunch || string.IsNullOrWhiteSpace(serverAddress)) return;
        serverAddress = serverAddress.Trim();
        await _initialStateTask;
        ModEnabledState.Apply(_modManager, _configRepo);

        if (ActiveAccount is { IsGuest: false, Token: not null and not "" })
        {
            StatusText = "Обновляем токен авторизации…";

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
                        Fail("Не удалось автоматически перелогиниться. Войдите в аккаунт заново на странице «Аккаунты».");
                        return;
                    }
                }
                else
                {
                    Fail("Срок действия токена истёк. Войдите в аккаунт заново на странице «Аккаунты».");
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
        try
        {
            SetStatus($"Получаем сведения о сервере {serverAddress}…");
            _logger.Information("Connecting to server {Address}", serverAddress);
            var (serverInfo, _) = await _hubApi.QueryServerInfoAsync(serverAddress, token);
            if (serverInfo?.Build == null)
            {
                Fail("Сервер не ответил. Проверьте адрес и подключение к сети.");
                return;
            }

            var build = serverInfo.Build;
            var engineVersion = build.EngineVersion;
            SetStatus($"Проверяем движок Robust {engineVersion}…");
            var (engineZip, engineSignature) = await _engineManager.EnsureEngineInstalledAsync(
                engineVersion, Progress($"Загружаем Robust {engineVersion}"), token);

            SetStatus("Загружаем файлы сервера…");
            if (string.IsNullOrEmpty(build.DownloadUrl) && string.IsNullOrEmpty(build.ManifestUrl))
            {
                var httpUri = HubApiClient.ParseSs14ToHttp(serverAddress);
                if (httpUri != null) build = build with { DownloadUrl = new Uri(httpUri, "client.zip").ToString() };
            }
            var (contentVersion, overlayZip) = await _contentManager.EnsureContentDownloadedAsync(
                build, Progress("Загружаем файлы сервера"), token);

            SetStatus("Запускаем Space Station 14…");
            var request = new LaunchRequest
            {
                ServerAddress = serverAddress,
                EngineVersion = engineVersion,
                ForkId = build.ForkId
            };
            var decision = await _addonManager.RunLaunchInterceptorsAsync(request);
            if (!decision.Proceed)
            {
                Fail(decision.CancelReason ?? "Запуск отменён дополнением лаунчера.");
                return;
            }

            _addonManager.EventBus.Publish(new GameStartingEvent(serverAddress, engineVersion, build.ForkId));
            var loggingOptions = await GameLoggingOptions.LoadAsync(_configRepo);
            var hwidOptions = await HwidSpooferOptions.LoadAsync(_configRepo);
            var hwidConfig = await ResolveLaunchHwidConfigAsync(hwidOptions);
            IReadOnlyCollection<IRobusterMod> modsToLaunch = ModEnabledState.IsRuntimeInjectionMode(_configRepo)
                ? Array.Empty<IRobusterMod>()
                : _modManager.Mods;
            var process = await _gameLauncher.LaunchGameAsync(
                engineZip, engineSignature, contentVersion, overlayZip, serverAddress, ActiveAccount,
                serverInfo, modsToLaunch, _packManager.Packs, request.Environment, token,
                loggingOptions,
                (isError, isLoader, line) =>
                {
                    var level = isError
                        ? Serilog.Events.LogEventLevel.Error
                        : isLoader
                            ? Serilog.Events.LogEventLevel.Debug
                            : Serilog.Events.LogEventLevel.Information;
                    var source = isLoader ? "loader" : (isError ? "game:err" : "game");
                    Robuster.App.Logging.LauncherLogFeed.Append(level, source, line);
                },
                hwidOptions,
                hwidConfig);
            _runtimeInjector.TrackGameProcess(process);
            RefreshCachedModsProcesses();
            RunningGameCount++;
            SetStatus(RunningGameCount > 1
                ? $"Space Station 14 запущена. Запущено игр: {RunningGameCount}."
                : "Space Station 14 запущена.");
            _ = _historyRepo.RecordAsync(serverAddress, serverAddress);
            WatchProcess(process);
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
            Fail($"Не удалось запустить игру: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            DownloadProgress = 0;
        }
    }

    private async Task<RobusterLaunchHwidConfig?> ResolveLaunchHwidConfigAsync(HwidSpooferOptions options)
    {
        if (!options.Enabled)
            return null;

        string modern;
        string legacy;

        if (options.BindToAccount && ActiveAccount is { } account)
        {
            modern = HwidSpooferOptions.NormalizeHex(account.ModernHwid);
            legacy = HwidSpooferOptions.NormalizeHex(account.LegacyHwid);
            var changed = false;

            if (string.IsNullOrEmpty(modern))
            {
                modern = HwidSpooferOptions.GenerateRandomHex();
                changed = true;
            }

            if (string.IsNullOrEmpty(legacy))
            {
                legacy = HwidSpooferOptions.GenerateRandomHex();
                changed = true;
            }

            if (changed)
            {
                await _accountRepo.UpdateAccountHwidsAsync(account.UserId, modern, legacy);
                ActiveAccount = account with { ModernHwid = modern, LegacyHwid = legacy };
                _logger.Information("Generated and bound HWIDs for account {Username}", account.Username);
            }
        }
        else
        {
            modern = HwidSpooferOptions.NormalizeHex(options.ForcedModernHwid);
            legacy = HwidSpooferOptions.NormalizeHex(options.ForcedLegacyHwid);
            if (string.IsNullOrEmpty(legacy))
                legacy = HwidSpooferOptions.GenerateRandomHex();
        }

        var adminGuid = ActiveAccount?.UserId.ToString() ?? string.Empty;
        return new RobusterLaunchHwidConfig(true, modern, legacy, adminGuid);
    }

    [RelayCommand]
    public void CancelLaunch()
    {
        if (!IsBusy) return;
        StatusText = "Отменяем подключение…";
        _launchCts?.Cancel();
    }

    private void WatchProcess(System.Diagnostics.Process process) => _ = Task.Run(async () =>
    {
        await process.WaitForExitAsync();
        Dispatcher.UIThread.Post(() =>
        {
            _runtimeInjector.UntrackGameProcess(process.Id);
            RefreshCachedModsProcesses();
            RunningGameCount = Math.Max(0, RunningGameCount - 1);
            HasLaunchError = process.ExitCode != 0;
            if (RunningGameCount == 0)
                StatusText = process.ExitCode == 0 ? "Игра закрыта. Можно подключиться снова." : $"Игра завершилась с кодом {process.ExitCode}. Подробности в журнале.";
            _addonManager.EventBus.Publish(new GameExitedEvent(process.ExitCode));
        });
    });

    private void RefreshCachedModsProcesses()
    {
        var modsNav = NavigationItems.FirstOrDefault(item => item.Id == "mods");
        if (modsNav?.CachedPage is ModsHubViewModel modsHub)
            modsHub.Patches.RefreshProcesses();
    }

    private IProgress<float> Progress(string label) => new Progress<float>(p =>
    {
        DownloadProgress = p;
        StatusText = $"{label}: {p:P0}";
    });

    private void SetStatus(string text)
    {
        DownloadProgress = 0;
        StatusText = text;
    }

    private void Fail(string text)
    {
        HasLaunchError = true;
        StatusText = text;
    }
}
