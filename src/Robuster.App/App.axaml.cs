using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Robuster.App.Logging;
using Robuster.App.Services;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Robuster.Core.DependencyInjection;
using Robuster.Core.Storage;
using Robuster.Engine;
using Robuster.Extensibility;
using Robuster.Modding;

namespace Robuster.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Loc.ApplyToResources();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        var config = Services.GetRequiredService<ConfigRepository>();
        Loc.SetLanguage(config.GetValueAsync("ui.language", Loc.Russian).GetAwaiter().GetResult());
        ThemeManager.Init(config);
        ParticleSettings.Init(config);
        var loggingOptions = GameLoggingOptions.LoadAsync(config).GetAwaiter().GetResult();
        LauncherRuntimeLogging.Configure(loggingOptions.LogLauncherFile, loggingOptions.LogLauncherVerbose);
        ThemeManager.AttachEventBus(Services.GetRequiredService<EventBus>());
        ProtocolHandlerService.EnsureRegisteredOnce(config);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindowViewModel = Services.GetRequiredService<MainWindowViewModel>();
            var mainWindow = new MainWindow
            {
                DataContext = mainWindowViewModel
            };
            desktop.MainWindow = mainWindow;

            SingleInstanceBridge.Active?.BindActivationHandler(uri =>
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (mainWindow.WindowState == Avalonia.Controls.WindowState.Minimized)
                        mainWindow.WindowState = Avalonia.Controls.WindowState.Normal;
                    mainWindow.Show();
                    mainWindow.Activate();
                    mainWindowViewModel.HandleExternalUri(uri);
                });
            });

            if (!string.IsNullOrWhiteSpace(SingleInstanceBridge.PendingStartupUri))
            {
                var startupUri = SingleInstanceBridge.PendingStartupUri;
                SingleInstanceBridge.PendingStartupUri = null;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => mainWindowViewModel.HandleExternalUri(startupUri));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // Core
        services.AddRobusterCore();

        services.AddSingleton<IRobusterLogger, ModDiscoveryLogger>();
        services.AddSingleton<ModManager>();
        services.AddSingleton<ResourcePackManager>();

        // Engine
        services.AddSingleton<EngineManager>();
        services.AddSingleton<ContentManager>();
        services.AddSingleton<GameLauncher>();
        services.AddSingleton<RuntimeInjectorService>();

        // Extensibility
        services.AddSingleton<EventBus>();
        services.AddSingleton<LauncherShell>();
        services.AddSingleton<Extensibility.ILauncherShell>(sp => sp.GetRequiredService<LauncherShell>());
        services.AddSingleton<Extensibility.IAddonStateStore, AddonStateStore>();
        services.AddSingleton(sp => new AddonManager(sp, sp.GetRequiredService<EventBus>(), sp.GetRequiredService<LauncherShell>(),
            sp.GetRequiredService<Extensibility.IAddonStateStore>(), Robuster.Core.Paths.LauncherPaths.DirAddonData));

        // ViewModels
        services.AddSingleton<MainWindowViewModel>();
    }
}
