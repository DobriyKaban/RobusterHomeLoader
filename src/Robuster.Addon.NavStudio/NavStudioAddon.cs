using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Robuster.Extensibility;

namespace Robuster.Addon.NavStudio;

public class NavStudioAddon : ILauncherAddon
{
    public string Id => "robuster.addon.navstudio";
    public string Name => "Nav Studio";
    public string Version => "1.0.0";
    public string Author => "Robuster Team";
    public string Description => "Окно настройки панели вкладок: положение (верх/низ/лево/право) и порядок вкладок.";

    public Task InitializeAsync(IAddonContext context, CancellationToken cancellationToken = default)
    {
        context.RegisterCommandPaletteEntry(new AddonCommand(
            Id: "navstudio.open",
            Title: "Настроить панель вкладок",
            Description: "Выбрать, где будет панель вкладок, и изменить порядок вкладок.",
            Execute: () =>
            {
                var shell = context.Shell;
                var tabs = context.Services.GetService(typeof(Robuster.App.ViewModels.MainWindowViewModel))
                    is Robuster.App.ViewModels.MainWindowViewModel main
                    ? main.NavigationItems.Select(item => (item.Id, item.Title)).ToList()
                    : [];
                var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
                var window = new NavStudioWindow(shell, tabs);
                if (owner != null) window.Show(owner);
                else window.Show();
                return Task.CompletedTask;
            }
        ));
        return Task.CompletedTask;
    }

    public Task ShutdownAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
