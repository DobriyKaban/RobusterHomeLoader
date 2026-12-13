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

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindowViewModel = Services.GetRequiredService<MainWindowViewModel>();
            desktop.MainWindow = new MainWindow
            {
                DataContext = mainWindowViewModel
            };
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

        // Extensibility
        services.AddSingleton<EventBus>();
        services.AddSingleton<PluginManager>();

        // ViewModels
        services.AddSingleton<MainWindowViewModel>();
    }
}
