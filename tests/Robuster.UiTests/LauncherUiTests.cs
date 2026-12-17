using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Robuster.App.Controls;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Robuster.Core.Auth;
using Robuster.Core.Storage;
using Robuster.Modding;
using Robuster.Plugin.SampleStore;
using Xunit;

namespace Robuster.UiTests;

public sealed class LauncherUiTests
{
    [AvaloniaFact]
    public void ToolsPageOpensAndToolCanBeSelected()
    {
        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "tools"));
            Dispatcher.UIThread.RunJobs();
            Assert.IsType<ToolsViewModel>(context.Main.CurrentPage);
            var tools = (ToolsViewModel)context.Main.CurrentPage;
            tools.OpenTool("content");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("content", tools.SelectedToolId);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ThemeProbe_StyleSetterDynamicResourceUpdates()
    {
        var button = new Button { Classes = { "primary" } };
        var window = new Window { Width = 300, Height = 100, Content = button };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var before = button.Background;
        Robuster.App.Services.ThemeManager.ApplyAccent(Avalonia.Media.Color.Parse("#2E9E6B"));
        Dispatcher.UIThread.RunJobs();
        var after = button.Background;

        Assert.NotEqual(before?.ToString(), after?.ToString());
        Assert.Equal("#ff2e9e6b", after?.ToString());
        window.Close();
    }

    [AvaloniaFact]
    public void ThemeManagerAndLanguageStartupPathKeepsMainWindowAlive()
    {
        using var context = new LauncherTestContext();
        Robuster.App.Services.ThemeManager.Init(new ConfigRepository(context.Database));
        Robuster.App.Services.Loc.SetLanguage(Robuster.App.Services.Loc.English);
        Robuster.App.Services.Loc.SetLanguage(Robuster.App.Services.Loc.Russian);

        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.Close();
    }

    [AvaloniaFact]
    public async Task AllScreensRenderAtDefaultAndMinimumSizes()
    {
        using var context = new LauncherTestContext();
        await context.Accounts.SaveAccountAsync(new Account(Guid.NewGuid(), "StationEngineer", "", DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow, true));
        await context.Accounts.SaveAccountAsync(new Account(Guid.NewGuid(), "LocalTest", "", DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow, false, true));
        context.AddPack("textures", "Текстуры станции");
        context.AddPack("audio", "Звуки далёкого космоса");
        var accounts = context.CreateAccounts();
        await accounts.ReloadAccountsAsync();
        var config = new ConfigRepository(context.Database);
        var mods = context.CreateMods(config);
        mods.Mods = new ObservableCollection<ModItemViewModel>(Enumerable.Range(1, 3).Select(index => new ModItemViewModel
        {
            SourceMod = new TestMod(), Id = index.ToString(), Name = index == 1 ? "Радиальное меню" : index == 2 ? "Интерфейс инженера" : "Тестовый мод",
            Version = "1.2.0", Description = "Дополнительные возможности клиента. Изменения применяются при следующем запуске.", IsEnabled = index != 3
        }));
        var packs = context.CreatePacks();
        context.Main.NavigationItems.First(item => item.Id == "accounts").CachedPage = accounts;
        var hub = context.CreateModsHub();
        hub.Patches = mods;
        hub.Packs = packs;
        context.Main.NavigationItems.First(item => item.Id == "mods").CachedPage = hub;
        context.Main.NavigationItems.Add(new NavigationItemViewModel
        {
            Id = "store", Title = "Каталог сообщества", ShortTitle = "Каталог", IconName = "layers", Section = "Расширения", PageFactory = () => new StoreView()
        });
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        try
        {
            foreach (var (width, height) in new[] { (1280, 820), (1000, 650) })
            {
                window.Width = width;
                window.Height = height;
                foreach (var item in context.Main.NavigationItems)
                {
                    context.Main.SelectNavigationItem(item);
                    Dispatcher.UIThread.RunJobs();
                    Capture(window, $"{item.Id}-{width}");
                    AssertVisibleButtonsWithinWindow(window);
                    Assert.Equal(width == 1000, window.Classes.Contains("compact"));
                    Assert.All(window.GetVisualDescendants().OfType<ProgressBar>().Where(progress => progress.IsEffectivelyVisible), progress =>
                    {
                        if (progress.Parent is Control parent) Assert.True(progress.Bounds.Width <= parent.Bounds.Width + 1,
                            $"Progress width {progress.Bounds.Width}; parent width {parent.Bounds.Width}; min {progress.MinWidth}; max {progress.MaxWidth}");
                    });
                }
                context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "servers"));
                var servers = Assert.IsType<ServersViewModel>(context.Main.CurrentPage);
                servers.SearchQuery = "no-such-station";
                Capture(window, $"servers-empty-{width}");
                servers.ResetFilters();
                accounts.DeleteAccount(accounts.SavedAccounts.First().Account);
                context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "accounts"));
                Capture(window, $"accounts-confirmation-{width}");
                accounts.CancelDeleteAccount();
                accounts.IsTfaRequired = true;
                Capture(window, $"accounts-two-factor-{width}");
                accounts.IsTfaRequired = false;
                context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "settings"));
                var settings = Assert.IsType<SettingsViewModel>(context.Main.CurrentPage);
                settings.ClearContentCache();
                Capture(window, $"settings-confirmation-{width}");
                settings.CancelClearContentCache();
                context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "mods"));
                hub.SelectedSubTab = 1;
                Dispatcher.UIThread.RunJobs();
                var savedPacks = packs.Packs;
                packs.Packs = [];
                Capture(window, $"packs-empty-{width}");
                packs.Packs = savedPacks;
                hub.SelectedSubTab = 0;
                Dispatcher.UIThread.RunJobs();
                var savedMods = mods.Mods;
                mods.Mods = [];
                Capture(window, $"mods-empty-{width}");
                mods.Mods = savedMods;
                context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "servers"));
                context.Main.IsBusy = true;
                context.Main.DownloadProgress = 0.42f;
                context.Main.StatusText = "Загружаем файлы сервера: 42%";
                Capture(window, $"launch-progress-{width}");
                context.Main.IsBusy = false;
                context.Main.DownloadProgress = 0;
                context.Main.StatusText = "Готов к подключению.";
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SearchWithKeyboardClearsSelectionWhenNothingMatches()
    {
        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        try
        {
            context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "servers"));
            Dispatcher.UIThread.RunJobs();
            var servers = Assert.IsType<ServersViewModel>(context.Main.CurrentPage);
            Assert.NotEmpty(servers.FilteredServers);
            var input = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "ServerSearch");
            input.Focus();
            window.KeyTextInput("impossible-search-query");
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(servers.FilteredServers);
            Assert.Null(servers.SelectedServer);
            Assert.True(servers.ShowEmptyState);
            var reset = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Сбросить фильтры"));
            Click(window, reset);
            Assert.NotEmpty(servers.FilteredServers);
            Assert.NotNull(servers.SelectedServer);
            Assert.Equal("", input.Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FavoriteToggleAndLanguageFiltersWork()
    {
        using var context = new LauncherTestContext();
        context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "servers"));
        var servers = Assert.IsType<ServersViewModel>(context.Main.CurrentPage);
        var server = servers.FilteredServers.First();
        await servers.ToggleFavoriteAsync(server);
        servers.ShowOnlyFavorites = true;
        Assert.Single(servers.FilteredServers);
        await servers.ToggleFavoriteAsync(server);
        Assert.Empty(servers.FilteredServers);
        Assert.Null(servers.SelectedServer);
        Assert.Contains("избранном", servers.EmptyTitle);
        servers.ShowOnlyFavorites = false;
        servers.FilterChips.First(chip => chip.Tag == "EN").IsChecked = true;
        Assert.All(servers.FilteredServers, entry => Assert.Contains("lang:en", entry.Tags));
        Assert.Single(servers.FilterChips, chip => chip.IsChecked);
        servers.ResetFilters();
        Assert.Equal(8, servers.FilteredServers.Count);
    }

    [AvaloniaFact]
    public async Task ResourcePackOrderMatchesActualOverlayAndSurvivesRefresh()
    {
        using var context = new LauncherTestContext();
        context.AddPack("first", "Первый пак");
        context.AddPack("second", "Второй пак");
        var packs = context.CreatePacks();
        var top = packs.Packs[0];
        var map = ResourcePackManager.BuildCanonicalFileMap(packs.Packs.Select(pack => pack.SourcePack));
        Assert.Equal(top.Id, await File.ReadAllTextAsync(map["/textures/shared.txt"]));
        Assert.False(top.CanMoveUp);
        packs.MoveDown(top);
        map = ResourcePackManager.BuildCanonicalFileMap(packs.Packs.Select(pack => pack.SourcePack));
        Assert.Equal(packs.Packs[0].Id, await File.ReadAllTextAsync(map["/textures/shared.txt"]));
        packs.Packs[1].IsEnabled = false;
        var topId = packs.Packs[0].Id;
        packs.RefreshPacks();
        Assert.Equal(topId, packs.Packs[0].Id);
        Assert.False(packs.Packs[1].IsEnabled);
        Assert.False(packs.Packs[1].CanMoveDown);
        Assert.Equal(new[] { 1, 2 }, packs.Packs.Select(pack => pack.Position));
        Assert.All(packs.Packs, pack => Assert.Equal(pack.IsEnabled, pack.SourcePack.IsEnabled));
    }

    [AvaloniaFact]
    public async Task AccountDeletionRequiresConfirmationAndNotifiesGuestState()
    {
        using var context = new LauncherTestContext();
        Account? changed = new Account(Guid.NewGuid(), "Sentinel", "", DateTimeOffset.MaxValue, DateTimeOffset.UtcNow);
        var accounts = context.CreateAccounts(account => changed = account);
        accounts.GuestUsernameInput = "TestGuest";
        await accounts.LoginAsGuestAsync();
        var account = Assert.Single(accounts.SavedAccounts).Account;
        accounts.DeleteAccount(account);
        Assert.Single(await context.Accounts.GetAllAccountsAsync());
        accounts.CancelDeleteAccount();
        Assert.Single(accounts.SavedAccounts);
        accounts.DeleteAccount(account);
        await accounts.ConfirmDeleteAccountAsync();
        Assert.Empty(accounts.SavedAccounts);
        Assert.Null(changed);
    }

    [AvaloniaFact]
    public async Task TwoFactorChallengeShowsCodeFieldAndKeepsPasswordHidden()
    {
        using var context = new LauncherTestContext { RequireTwoFactor = true };
        var accounts = context.CreateAccounts();
        accounts.UsernameInput = "TestUser";
        accounts.PasswordInput = "test-password";
        await accounts.LoginAsync();
        Assert.True(accounts.IsTfaRequired);
        context.Main.NavigationItems.First(item => item.Id == "accounts").CachedPage = accounts;
        context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "accounts"));
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var input = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "TfaInput");
            Assert.True(input.IsVisible);
            var password = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "PasswordInput");
            Assert.Equal('●', password.PasswordChar);
            accounts.TfaCodeInput = "12";
            await accounts.LoginAsync();
            Assert.Contains("шестизначный", accounts.ErrorMessage);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CacheDeletionIsNeverTriggeredByOpeningConfirmationAndIsBlockedDuringGame()
    {
        var settings = new SettingsViewModel(canClearCache: () => false);
        settings.ClearContentCache();
        Assert.True(settings.IsCacheConfirmationVisible);
        Assert.Null(settings.StatusMessage);
        settings.ConfirmClearContentCache();
        Assert.True(settings.HasError);
        Assert.Contains("нельзя", settings.StatusMessage);
        settings.CancelClearContentCache();
        Assert.False(settings.IsCacheConfirmationVisible);
    }

    [AvaloniaFact]
    public void DirectConnectValidatesAddressAndLocalhostShortcutWorks()
    {
        using var context = new LauncherTestContext();
        string? connected = null;
        var direct = new DirectConnectViewModel(context.Hub, address => connected = address);
        direct.ServerAddress = "ss14://bad host:wrong";
        direct.Connect();
        Assert.Null(connected);
        Assert.True(direct.HasError);
        direct.UseLocalhost();
        Assert.False(direct.HasError);
        direct.Connect();
        Assert.Equal("ss14://localhost:1212", connected);
    }

    [AvaloniaFact]
    public async Task OfflineHubHasExplicitErrorAndNoFakeServers()
    {
        using var context = new LauncherTestContext { HubUnavailable = true };
        var servers = new ServersViewModel(context.Hub, context.Favorites, _ => { });
        await servers.ForceReloadServersAsync();
        Assert.True(servers.HasLoadError);
        Assert.True(servers.ShowEmptyState);
        Assert.False(servers.IsLoading);
        Assert.Empty(servers.FilteredServers);
    }

    [AvaloniaFact]
    public async Task ModEnabledStatePersistsAcrossViewModels()
    {
        using var context = new LauncherTestContext();
        File.Copy(typeof(RefreshableTestMod).Assembly.Location, Path.Combine(context.ModsDirectory, "TestMods.dll"));
        var config = new ConfigRepository(context.Database);

        var first = context.CreateMods(config);
        Assert.NotEmpty(first.Mods);
        Assert.All(first.Mods, mod => Assert.False(mod.IsEnabled));

        var target = first.Mods[0];
        target.IsEnabled = true;

        for (var attempt = 0; attempt < 50; attempt++)
        {
            var saved = await config.GetValueAsync("mods.enabled", "");
            if (saved.Contains(target.Id)) break;
            await Task.Delay(20);
        }

        var second = context.CreateMods(config);
        var restored = Assert.Single(second.Mods, mod => mod.Id == target.Id);
        Assert.True(restored.IsEnabled);
        Assert.All(second.Mods.Where(mod => mod.Id != target.Id), mod => Assert.False(mod.IsEnabled));
    }

    [AvaloniaFact]
    public void ModRefreshKeepsSourceAndSwitchInSync()
    {
        using var context = new LauncherTestContext();
        File.Copy(typeof(RefreshableTestMod).Assembly.Location, Path.Combine(context.ModsDirectory, "TestMods.dll"));
        var config = new ConfigRepository(context.Database);
        var mods = context.CreateMods(config);
        var item = Assert.Single(mods.Mods, mod => mod.SourceMod is CatalogMod catalog && catalog.EntryPointType == typeof(RefreshableTestMod).FullName);
        item.IsEnabled = false;
        mods.RefreshMods();
        item = Assert.Single(mods.Mods, mod => mod.SourceMod is CatalogMod catalog && catalog.EntryPointType == typeof(RefreshableTestMod).FullName);
        Assert.False(item.IsEnabled);
        Assert.False(item.SourceMod.IsEnabled);
        item.IsEnabled = true;
        Assert.True(item.SourceMod.IsEnabled);
    }

    [AvaloniaFact]
    public void ModSelectionAndDiagnosticsWork()
    {
        using var context = new LauncherTestContext();
        File.Copy(typeof(RefreshableTestMod).Assembly.Location, Path.Combine(context.ModsDirectory, "TestMods.dll"));
        var config = new ConfigRepository(context.Database);
        var mods = context.CreateMods(config);
        Assert.NotEmpty(mods.Mods);
        Assert.NotNull(mods.SelectedMod);
        Assert.True(mods.SelectedMod.IsSelected);

        // Test search query filtering
        mods.HookSearchQuery = "NonExistentMethod12345";
        Assert.Empty(mods.FilteredSelectedHooks);
        Assert.False(mods.HasFilteredHooks);

        mods.HookSearchQuery = "";
        Assert.Equal(mods.SelectedMod.Hooks.Count, mods.FilteredSelectedHooks.Count());
        Assert.Equal(mods.SelectedMod.Hooks.Count > 0, mods.HasFilteredHooks);
    }

    [AvaloniaFact]
    public void CorruptPackIconUsesSvgFallbackWithoutBreakingScreen()
    {
        using var context = new LauncherTestContext();
        context.AddPack("broken-icon", "Пак с повреждённой иконкой");
        File.WriteAllText(Path.Combine(context.PacksDirectory, "broken-icon", "icon.png"), "not an image");
        var packs = context.CreatePacks();
        var item = Assert.Single(packs.Packs);
        Assert.False(item.HasIcon);
        var hub = context.CreateModsHub();
        hub.Packs = packs;
        hub.SelectedSubTab = 1;
        context.Main.NavigationItems.First(navigation => navigation.Id == "mods").CachedPage = hub;
        context.Main.SelectNavigationItem(context.Main.NavigationItems.First(navigation => navigation.Id == "mods"));
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        try { Capture(window, "packs-icon-fallback"); }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void BottomNavigationHasLabelsAndSwitchesPagesWithMouse()
    {
        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var buttons = window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("navItem")).ToArray();
            Assert.Equal(8, buttons.Length);
            Assert.All(buttons, button =>
            {
                var point = button.TranslatePoint(default, window)!.Value;
                Assert.True(point.X < 240);
                Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), text => !string.IsNullOrWhiteSpace(text.Text));
            });
            Click(window, buttons[2]);
            Assert.IsType<DirectConnectViewModel>(context.Main.CurrentPage);
            Assert.Equal("direct", context.Main.SelectedNavigationItem?.Id);
            Assert.Contains("selected", buttons[2].Classes);

            Click(window, buttons[6]);
            Assert.IsType<ConsoleViewModel>(context.Main.CurrentPage);
            Assert.Equal("console", context.Main.SelectedNavigationItem?.Id);
            Assert.Contains("selected", buttons[6].Classes);

            context.Shell.Position = Robuster.Extensibility.NavPanelPosition.Bottom;
            Dispatcher.UIThread.RunJobs();
            Assert.All(buttons, button =>
            {
                var point = button.TranslatePoint(default, window)!.Value;
                Assert.True(point.Y > window.Bounds.Height - 110);
            });
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SvgIconsRenderEveryDefinitionWithoutExceptions()
    {
        var kinds = new[] { "brand", "server", "connect", "user", "users", "mods", "layers", "settings", "search", "refresh", "star", "star-filled", "play", "folder", "trash", "key", "up", "down", "right", "check", "close", "shield", "copy", "globe", "signal", "clock", "info", "alert", "storage", "terminal", "station" };
        var panel = new WrapPanel();
        foreach (var kind in kinds) panel.Children.Add(new VectorIcon { Kind = kind, Width = 48, Height = 48, Margin = new Thickness(12) });
        var window = new Window { Width = 720, Height = 400, Content = panel };
        window.Show();
        try { Capture(window, "svg-icons"); }
        finally { window.Close(); }
    }

    private static void Click(Window window, Control control)
    {
        Dispatcher.UIThread.RunJobs();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        Assert.True(bitmap.PixelSize.Width >= 700);
        var output = Environment.GetEnvironmentVariable("ROBUSTER_UI_ARTIFACTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        bitmap.Save(Path.Combine(output, name + ".png"));
    }

    private static void AssertVisibleButtonsWithinWindow(Window window)
    {
        foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible))
        {
            var point = button.TranslatePoint(default, window);
            if (point == null) continue;
            Assert.True(point.Value.X >= -1 && point.Value.X + button.Bounds.Width <= window.Bounds.Width + 1,
                $"Button extends horizontally beyond window: {button.Content}");
        }
    }

    [AvaloniaFact]
    public void ModsDualInjectionModeSwitchesAndFitsAtDefaultAndCompactWidths()
    {
        using var context = new LauncherTestContext();
        var config = new ConfigRepository(context.Database);
        var mods = context.CreateMods(config);
        mods.Mods = new ObservableCollection<ModItemViewModel>
        {
            new()
            {
                SourceMod = new TestMod(),
                Id = "alpha",
                Name = "Alpha Harmony Patch",
                Version = "1.0.0",
                Description = "Тестовый патч двойного режима.",
                IsEnabled = true
            },
            new()
            {
                SourceMod = new TestMod(),
                Id = "beta",
                Name = "Beta Visual Tweaks",
                Version = "2.1.0",
                Description = "Отключенный патч для проверки Вкл/Выкл.",
                IsEnabled = false
            }
        };
        mods.SelectedMod = mods.Mods[0];

        Assert.Equal("Вкл", mods.Mods[0].StateDisplay);
        Assert.Equal("Выкл", mods.Mods[1].StateDisplay);
        Assert.True(mods.IsPreloadMode);
        Assert.False(mods.IsRuntimeMode);

        var hub = context.CreateModsHub();
        hub.Patches = mods;
        context.Main.NavigationItems.First(item => item.Id == "mods").CachedPage = hub;

        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        try
        {
            context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "mods"));
            Dispatcher.UIThread.RunJobs();

            mods.SelectRuntimeMode();
            Dispatcher.UIThread.RunJobs();
            Assert.True(mods.IsRuntimeMode);
            Assert.True(Robuster.App.Services.ModEnabledState.IsRuntimeInjectionMode(new ConfigRepository(context.Database)));

            foreach (var (width, height) in new[] { (1280, 820), (1000, 650) })
            {
                window.Width = width;
                window.Height = height;
                Dispatcher.UIThread.RunJobs();
                Capture(window, $"mods-runtime-{width}");
                AssertVisibleButtonsWithinWindow(window);
            }

            mods.SelectPreloadMode();
            Dispatcher.UIThread.RunJobs();
            Assert.True(mods.IsPreloadMode);
        }
        finally { window.Close(); }
    }

    private sealed class TestMod : IRobusterMod
    {
        public string Id => "test";
        public string Name => "Test Mod";
        public string Version => "1.0";
        public string Description => "Test mod";
        public bool IsEnabled { get; set; } = true;
        public void OnPreload(IModContext context) { }
        public void OnEngineLoaded(IModContext context) { }
    }
}
