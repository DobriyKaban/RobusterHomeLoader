using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Core;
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
    private readonly ServerHealthRepository _serverHealthRepo;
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
    private int _launchInProgress;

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
        ServerHealthRepository serverHealthRepo,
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
        _serverHealthRepo = serverHealthRepo;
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
                PageFactory = () => new ServersViewModel(_hubApi, _favoriteRepo, address => _ = LaunchServerAsync(address), _proxySettings)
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

            // Step 1: import accounts from official SS14 launchers and re-adopt tokens they rotated.
            // The official auth server invalidates a token once it has been used to refresh, so a
            // copy imported on a previous launch can already be dead by now.
            LauncherMigrationService.OfficialLauncherSync? sync = null;
            try
            {
                sync = await LauncherMigrationService.SyncWithOfficialLaunchersAsync(_accountRepo);
                if (sync.Changed)
                {
                    _logger.Information(
                        "Official launcher sync: {Imported} account(s) imported, {Adopted} rotated token(s) adopted.",
                        sync.Imported, sync.Adopted);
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

            // Step 3: Auto-refresh the token on startup, but only when it is actually running low.
            // A token adopted from the official launcher in step 1 is live as-is; a token with weeks
            // left is live too, and rotating it would invalidate the copy sitting in the account DB
            // for no benefit. See Account.NeedsTokenRefresh.
            // Adoption only earns a pass while the adopted token is actually alive. If the official
            // launcher's copy has already expired, suppressing the refresh here would also suppress
            // the re-auth fallback inside that block — a guaranteed 401 with the recovery path deleted.
            var adoptedOnStartup = ActiveAccount != null && sync?.WasAdopted(ActiveAccount.UserId) == true
                                   && ActiveAccount.TokenExpires > DateTimeOffset.UtcNow;
            if (ActiveAccount is { IsGuest: false, Token: not null and not "" } && !adoptedOnStartup && ActiveAccount.NeedsTokenRefresh())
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
    public Task LaunchServerAsync(string? serverAddress) => LaunchServerRequestedAsync(serverAddress, isFailover: false);

    private async Task LaunchServerRequestedAsync(string? serverAddress, bool isFailover)
    {
        if (!CanLaunch || string.IsNullOrWhiteSpace(serverAddress))
        {
            _logger.Information("Launch request for {Address} ignored: the launcher is busy", serverAddress ?? "<no address>");
            return;
        }

        // Atomic, and raised before the first await. CanLaunch only reads IsBusy, which used to be set
        // after the sync and the refresh had completed, so a second activation landing inside that
        // window slipped through and spawned a second client one second later. That second launch
        // refreshed the token again and thereby killed the copy the first client was already holding.
        if (Interlocked.Exchange(ref _launchInProgress, 1) == 1)
        {
            _logger.Information("Launch request for {Address} ignored: another launch is already in progress", serverAddress);
            return;
        }

        IsBusy = true;
        try
        {
            await LaunchServerCoreAsync(serverAddress.Trim(), isFailover);
        }
        finally
        {
            Interlocked.Exchange(ref _launchInProgress, 0);
            IsBusy = false;
            DownloadProgress = 0;
        }
    }

    private async Task LaunchServerCoreAsync(string serverAddress, bool isFailover)
    {
        await _initialStateTask;
        ModEnabledState.Apply(_modManager, _configRepo);

        // A station this machine already watched go silent on the handshake is not worth another
        // forty seconds of downloads and client boot. The record of it is local, so the decision
        // costs one database read: switch to the same-build instance that did answer, before the
        // player sees a spinner at all. Only silence qualifies — a refusal or a rejected token says
        // something about the player or the account, and another server would answer the same way.
        if (!isFailover && await FailoverEnabledAsync())
        {
            var reroute = await RerouteAwayFromKnownDeadStationAsync(serverAddress);
            if (reroute != null)
            {
                _logger.Warning(
                    "Station {Dead} is recorded silent and a same-build station {Target} has answered before; connecting to the latter without launching the former",
                    serverAddress, reroute);
                await LaunchServerCoreAsync(reroute, isFailover: true);
                return;
            }
        }

        // Re-read the official launcher's store before every launch. If it was used while this
        // launcher was open it rotated the token, and our snapshot would get the game rejected with
        // 401 halfway through the handshake — the exact failure where UDP connects and the lobby
        // still says "Не удалось подключиться к серверу: 401 (Unauthorized)".
        LauncherMigrationService.OfficialLauncherSync? preLaunchSync = null;
        try
        {
            preLaunchSync = await LauncherMigrationService.SyncWithOfficialLaunchersAsync(_accountRepo);
            if (preLaunchSync.Changed)
            {
                ActiveAccount = await _accountRepo.GetActiveAccountAsync() ?? ActiveAccount;
                _logger.Information(
                    "Official launcher sync before launch: {Imported} imported, {Adopted} token(s) adopted.",
                    preLaunchSync.Imported, preLaunchSync.Adopted);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Pre-launch official launcher sync failed; continuing with the stored token");
        }

        // Refresh only when the token genuinely needs it, and never while a client we launched is
        // still holding the current one: that client presents the token tens of seconds from now, once
        // its content has finished preloading, and rotating it here invalidates that copy. The old
        // unconditional refresh produced four rotations in fifty seconds and a 401 in the handshake.
        var adoptedBeforeLaunch = ActiveAccount != null && preLaunchSync?.WasAdopted(ActiveAccount.UserId) == true
                                  && ActiveAccount.TokenExpires > DateTimeOffset.UtcNow;
        if (adoptedBeforeLaunch)
            _logger.Information(
                "Using the official launcher's token for {Username} as-is; refreshing it now would rotate it away from that launcher",
                ActiveAccount!.Username);

        var clientHoldsTheToken = RunningGameCount > 0;
        if (clientHoldsTheToken)
            _logger.Information(
                "Not refreshing the token: {Count} running client(s) were handed it and will present it during their handshake",
                RunningGameCount);

        // Refusing to rotate is right, but launching on an already expired token anyway would just
        // reproduce the 401 in a quieter costume. Say which of the two it is.
        if (clientHoldsTheToken && ActiveAccount is { Status: AccountStatus.NeedReauth })
        {
            StatusText = "Запущенная игра держит токен, который уже истёк, а обновить его нельзя, пока он у неё. " +
                         "Закрой запущенную игру и подключись заново.";
            HasLaunchError = true;
            _logger.Error(
                "Not launching: {Count} running client(s) hold the token for {Username} and it has already expired",
                RunningGameCount, ActiveAccount.Username);
            return;
        }

        var tokenIsHealthy = ActiveAccount is { IsGuest: false, Token: not null and not "" }
                             && !ActiveAccount.NeedsTokenRefresh();
        if (tokenIsHealthy && !adoptedBeforeLaunch && !clientHoldsTheToken)
            _logger.Information(
                "Not refreshing the token for {Username}: it stays valid until {Expires:u}",
                ActiveAccount!.Username, ActiveAccount.TokenExpires);

        if (ActiveAccount is { IsGuest: false, Token: not null and not "" }
            && !adoptedBeforeLaunch && !clientHoldsTheToken && ActiveAccount.NeedsTokenRefresh())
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
            else
            {
                // A failed refresh used to be ignored unless TokenExpires had already passed, so a
                // stale imported token silently produced an unauthorized join.
                _logger.Warning("Token refresh failed for {Username}: {Reason}", ActiveAccount.Username, refreshResult.ErrorMessage);

                var savedPassword = ActiveAccount.SavedPassword;
                if (!string.IsNullOrEmpty(savedPassword))
                {
                    StatusText = "Токен не обновился, пробуем перелогиниться по сохранённому паролю…";
                    var reauthResult = await _authApi.AuthenticateAsync(ActiveAccount.Username, savedPassword);
                    if (reauthResult.Success && reauthResult.Account != null)
                    {
                        var reauthed = reauthResult.Account with { SavedPassword = savedPassword };
                        await _accountRepo.SaveAccountAsync(reauthed);
                        ActiveAccount = reauthed;
                        await UpdateActiveAccountDisplayAsync();
                        _logger.Information("Re-authenticated successfully with saved password for {Username}", ActiveAccount.Username);
                    }
                    else
                    {
                        StatusText = $"Автовход не удался: {reauthResult.ErrorMessage ?? "неверные данные"}. Обновите пароль на странице «Аккаунты».";
                        HasLaunchError = true;
                        return;
                    }
                }
                else
                {
                    StatusText = "Не удалось обновить токен, сохранённого пароля нет. Вход в аккаунт не выполнен — сервер может отклонить подключение.";
                    _logger.Warning("No saved password for {Username}; continuing with a possibly stale token", ActiveAccount.Username);

                    // An explicit rejection is not a maybe. Continuing would download the engine and
                    // the server files and only then fail inside the handshake with 401, which looks
                    // like a network problem. Stop here with the one action that actually fixes it.
                    if (refreshResult.TokenRejected)
                    {
                        StatusText = "Сервер авторизации отверг токен этого аккаунта, а сохранённого пароля нет. " +
                                     "Войди заново на странице «Аккаунты» или запусти официальный лаунчер SS14 — " +
                                     "он обновит токен, а лаунчер подхватит его перед запуском.";
                        HasLaunchError = true;
                        _logger.Error(
                            "Not launching: the auth server rejected the token for {Username}; a dead token only produces 401 in the handshake",
                            ActiveAccount.Username);
                        return;
                    }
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
        // Declared outside the try so the finally can disarm it when the launch never reached the
        // spawn: an armed watchdog with no client behind it would fire a stall verdict forty-five
        // seconds after an unrelated failure and blame a station that was never contacted.
        HandshakeWatchdog? handshake = null;
        Process? launchedProcess = null;
        try
        {
            StatusText = $"Получаем сведения о сервере {serverAddress}…";
            _logger.Information("Connecting to server {Address}", serverAddress);
            var (serverInfo, _) = await _hubApi.QueryServerInfoAsync(serverAddress, token);
            if (serverInfo?.Build == null)
            {
                var hint = _proxySettings.IsEnabled
                    ? " Прокси включён (Инструменты → Прокси) — возможно, он не отвечает."
                    : " Если провайдер блокирует станцию, включи VPN или прокси в Инструменты → Прокси.";
                StatusText = $"Сервер не ответил на запрос сведений{hint}";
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

            // Read once and demanded non-null: the downloads above can take minutes, and a logout
            // during them clears this property, which would send the client out with no auth token at
            // all and produce the same 401 several seconds later with nothing to point at.
            var launchAccount = ActiveAccount
                                ?? throw new InvalidOperationException(
                                    "The active account disappeared while the game files were being prepared.");
            _pluginManager.EventBus.Publish(new GameStartingEvent(serverAddress, engineVersion, build.ForkId));

            // The client drives its own connect dialog, and Robust gives the login handshake no
            // timeout: once the transport says "Connected" the client waits for the station's reply
            // and the dialog sits on "Подключение к серверу…" until the transport gives up about a
            // minute later. A station that hangs inside its own login approval is therefore
            // indistinguishable from a launcher that is still working. The watchdog reads the
            // client's log so the launcher can say which of the two it is, while it is happening.
            var handshake2 = new HandshakeWatchdog(Constants.HandshakeStallGrace);
            handshake = handshake2;
            handshake2.StageChanged += stage => Dispatcher.UIThread.Post(() => ApplyHandshakeStage(stage, serverAddress));
            handshake2.Verdict += verdict => _ = ReportHandshakeVerdictAsync(verdict, serverAddress, serverInfo, launchedProcess, isFailover);

            var process = await _gameLauncher.LaunchGameAsync(
                engineZip, engineSignature, contentVersion, overlayZip, serverAddress, launchAccount,
                serverInfo, _modManager.Mods, _packManager.Packs, token, handshake2);
            launchedProcess = process;
            RunningGameCount++;
            StatusText = RunningGameCount > 1
                ? $"Space Station 14 запущена. Запущено игр: {RunningGameCount}."
                : "Space Station 14 запущена.";
            _ = _historyRepo.RecordAsync(serverAddress, serverAddress);
            _ = Task.Run(async () =>
            {
                await process.WaitForExitAsync();
                handshake2.Dispose();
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
            if (launchedProcess is null) handshake?.Dispose();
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

    /// <summary>
    /// Mirror of the client's handshake progress in the launcher's own status line. Without it the
    /// launcher goes quiet the moment the game starts, which is exactly when a hung station stops
    /// answering.
    /// </summary>
    private void ApplyHandshakeStage(HandshakeStage stage, string serverAddress)
    {
        // Failed is deliberately not handled here: the verdict handler owns that case, because the
        // player needs the reason and the working alternatives, not just "something went wrong".
        switch (stage)
        {
            case HandshakeStage.Resolving:
                StatusText = $"Игра стучится на {serverAddress}…";
                break;
            case HandshakeStage.TransportConnected:
                StatusText = $"Соединение с {serverAddress} установлено, ждём ответ станции на рукопожатие…";
                break;
            case HandshakeStage.Completed:
                StatusText = $"{serverAddress} ответила — игра в лобби.";
                break;
        }
    }

    private async Task ReportHandshakeVerdictAsync(
        HandshakeVerdict verdict,
        string serverAddress,
        ServerInfo? serverInfo,
        Process? process,
        bool isFailover)
    {
        _logger.Warning(
            "Handshake with {Address} ended as {Outcome} after {Elapsed:c} — {Reason}",
            serverAddress, verdict.Outcome, verdict.Elapsed, verdict.Reason);

        if (verdict.Outcome == HandshakeOutcome.Interrupted) return;

        var recorded = default(ServerHealthEntry?);
        var alternatives = new List<ServerHealthEntry>();
        try
        {
            recorded = await _serverHealthRepo.RecordAsync(
                serverAddress,
                serverInfo?.Build?.ForkId,
                serverInfo?.Build?.Version,
                MapVerdict(verdict.Outcome),
                verdict.Reason);

            if (verdict.Outcome != HandshakeOutcome.Completed)
                alternatives = await _serverHealthRepo.GetWorkingAlternativesAsync(
                    serverInfo?.Build?.ForkId, serverInfo?.Build?.Version, serverAddress);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Recording server health for {Address} failed", serverAddress);
        }

        if (verdict.Outcome == HandshakeOutcome.Completed)
        {
            Dispatcher.UIThread.Post(() => ApplyHandshakeStage(HandshakeStage.Completed, serverAddress));
            return;
        }

        // The client is stuck behind a modal connect dialog that will not lead anywhere: the station
        // has stopped answering, and the only thing the player can do with that window is close it.
        // Leaving it open is what players call "вечное подключение", so the launcher closes it and
        // says why instead of waiting for the transport to time out on its own.
        if (process is { HasExited: false })
        {
            try
            {
                process.Kill(entireProcessTree: true);
                _logger.Information("Closed the stuck client for {Address} (PID {Pid})", serverAddress, process.Id);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Killing the stuck client for {Address} failed", serverAddress);
            }
        }

        var message = BuildVerdictText(verdict, serverAddress, recorded, alternatives);

        // A hung instance is not a hung cluster. The shards of one project serve the identical
        // client build, so moving the player one label over costs them a round and nothing else —
        // which is why the fallback below is restricted to the same fork id and version hash. Only
        // silence qualifies: a refused connection or a rejected token says something about the
        // player or the account, and another server would say the same thing back.
        string? replacement = null;
        if (verdict.Outcome == HandshakeOutcome.ServerSilent && !isFailover && await FailoverEnabledAsync())
        {
            replacement = await FindSameBuildReplacementAsync(serverAddress, serverInfo, CancellationToken.None);
            if (replacement != null)
                _logger.Warning(
                    "Station {Failed} went silent inside the login handshake; reconnecting to {Replacement}, which serves the same build {Fork}/{Version}",
                    serverAddress, replacement, serverInfo?.Build?.ForkId, serverInfo?.Build?.Version);
        }

        var target = replacement;
        Dispatcher.UIThread.Post(() =>
        {
            HasLaunchError = target == null;
            StatusText = target == null
                ? message
                : $"Станция {serverAddress} приняла соединение и замолчала на рукопожатии — это зависание самой станции, не лаунчера. Переподключаю на {target}: тот же билд, другой инстанс.";
        });

        if (target != null)
            Dispatcher.UIThread.Post(() => _ = LaunchServerRequestedAsync(target, isFailover: true));
    }

    private const string FailoverConfigKey = "launch.failover";
    private const int MaxFailoverProbes = 6;

    /// <summary>
    /// The address to use instead of <paramref name="serverAddress"/>, when this machine has already
    /// seen that station hang on the handshake and knows a station of the identical fork build that
    /// answered. Null means "nothing to reroute around", and every step here is a local database
    /// read: the point of the gate is to decide before spending network time and client boot.
    /// </summary>
    private async Task<string?> RerouteAwayFromKnownDeadStationAsync(string serverAddress)
    {
        ServerHealthEntry? entry;
        List<ServerHealthEntry> alternatives;
        try
        {
            entry = await _serverHealthRepo.GetAsync(serverAddress);
            alternatives = await _serverHealthRepo.GetWorkingAlternativesAsync(
                entry?.ForkId, entry?.BuildVersion, serverAddress);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Health lookup for {Address} failed; launching it normally", serverAddress);
            return null;
        }

        var target = FailoverPlanner.PickRerouteTarget(entry, alternatives);
        if (target == null)
        {
            if (entry is { Verdict: ServerVerdict.Silent, Failures: >= 1 })
                _logger.Information(
                    "Station {Address} went silent {Failures} time(s) before but no same-build station is known to have answered; launching it anyway",
                    serverAddress, entry.Failures);
            return null;
        }

        Dispatcher.UIThread.Post(() =>
        {
            StatusText = $"Станция {serverAddress} уже зависала на рукопожатии {entry!.Failures} раз — " +
                         $"подключаю к {target}: тот же билд, живой инстанс.";
        });
        return target;
    }

    private async Task<bool> FailoverEnabledAsync()
    {
        try
        {
            return await _configRepo.GetValueAsync(FailoverConfigKey, true);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Reading {Key} failed; failing over anyway", FailoverConfigKey);
            return true;
        }
    }

    /// <summary>
    /// Another station of the very same fork build that is worth trying, or null when there is
    /// nothing to suggest. Probing is bounded and skips stations this machine already saw go silent,
    /// so a dead cluster costs one round of requests rather than a minute per shard.
    /// </summary>
    private async Task<string?> FindSameBuildReplacementAsync(
        string failedAddress,
        ServerInfo? failedInfo,
        CancellationToken cancellationToken)
    {
        var fork = failedInfo?.Build?.ForkId;
        var version = failedInfo?.Build?.Version;
        if (string.IsNullOrEmpty(fork) || string.IsNullOrEmpty(version)) return null;

        var knownGood = await _serverHealthRepo.GetWorkingAlternativesAsync(fork, version, failedAddress);
        if (knownGood.Count > 0) return knownGood[0].Address;

        var hubServers = await _hubApi.GetHubServersAsync(cancellationToken);
        if (hubServers.Count == 0) return null;

        // Stations this machine already saw go silent are skipped, so a whole dead cluster costs one
        // round of probes rather than a minute per shard.
        var knownBad = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in hubServers)
        {
            try
            {
                if ((await _serverHealthRepo.GetAsync(entry.Address)) is { Failures: > 0 })
                    knownBad.Add(entry.Address);
            }
            catch
            {
                // No readable record is not a reason to skip a station.
            }
        }

        var usable = FailoverPlanner.Candidates(
            failedAddress, hubServers, s => knownBad.Contains(s.Address), MaxFailoverProbes);
        if (usable.Count == 0) return null;

        _logger.Information(
            "Probing {Count} shards of {Suffix} for build {Fork}/{Version}",
            usable.Count, FailoverPlanner.ShardsSuffix(failedAddress), fork, version);

        var results = await Task.WhenAll(usable.Select(c => ProbeSameBuildAsync(c.Address, fork, version, cancellationToken)));
        for (var i = 0; i < usable.Count; i++)
            if (results[i]) return usable[i].Address;

        return null;
    }

    private async Task<bool> ProbeSameBuildAsync(string address, string fork, string version, CancellationToken cancellationToken)
    {
        try
        {
            var (info, _) = await _hubApi.QueryServerInfoAsync(address, cancellationToken);
            var matches = string.Equals(info?.Build?.ForkId, fork, StringComparison.Ordinal)
                          && string.Equals(info?.Build?.Version, version, StringComparison.Ordinal);
            if (matches)
                _logger.Information("Failover candidate {Address} serves the same build {Fork}/{Version}", address, fork, version);
            return matches;
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failover probe for {Address} failed", address);
            return false;
        }
    }

    private static ServerVerdict MapVerdict(HandshakeOutcome outcome) => outcome switch
    {
        HandshakeOutcome.Completed => ServerVerdict.Ok,
        HandshakeOutcome.ServerSilent => ServerVerdict.Silent,
        HandshakeOutcome.AuthRejected => ServerVerdict.AuthRejected,
        HandshakeOutcome.Refused => ServerVerdict.Refused,
        _ => ServerVerdict.Interrupted
    };

    private static string BuildVerdictText(
        HandshakeVerdict verdict,
        string serverAddress,
        ServerHealthEntry? entry,
        IReadOnlyList<ServerHealthEntry> alternatives)
    {
        var repeats = entry is { Failures: > 1 }
            ? $" Это уже {entry.Failures}-я попытка подряд на этой станции."
            : "";
        var alternativesText = alternatives.Count > 0
            ? $" Станции того же билда, которые отвечали: {string.Join(", ", alternatives.Select(a => a.Address))}."
            : "";

        return verdict.Outcome switch
        {
            HandshakeOutcome.ServerSilent =>
                $"Станция {serverAddress} приняла соединение, но за {verdict.Elapsed.TotalSeconds:F0} с не ответила " +
                "на рукопожатие — зависание на стороне самой станции, а не лаунчера: тот же движок, тот же " +
                "аккаунт и те же файлы сервера подключаются к другим её серверам без изменений. " +
                $"Клиент закрыт.{repeats}{alternativesText}",
            HandshakeOutcome.AuthRejected =>
                $"Сервер авторизации отверг токен аккаунта при рукопожатии на {serverAddress} (401/403). " +
                "Войди заново на странице «Аккаунты» или запусти официальный лаунчер SS14 — он обновит токен, " +
                "а этот лаунчер подхватит его перед запуском." + repeats,
            HandshakeOutcome.Refused =>
                $"Станция {serverAddress} отклонила подключение: {verdict.Reason}." + repeats + alternativesText,
            _ => $"Подключение к {serverAddress} прервано: {verdict.Reason}."
        };
    }
}
