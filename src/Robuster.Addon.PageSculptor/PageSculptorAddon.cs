using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Robuster.Extensibility;

namespace Robuster.Addon.PageSculptor;

public class PageSculptorAddon : ILauncherAddon
{
    private static readonly IBrush SideBackground = new SolidColorBrush(Color.Parse("#131019"));
    private static readonly IBrush SideBorder = new SolidColorBrush(Color.Parse("#3A2D50"));
    private static readonly IBrush QuickItemBackground = new SolidColorBrush(Color.Parse("#231932"));
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#F1ECF8"));

    public string Id => "robuster.addon.pagesculptor";
    public string Name => "Page Sculptor";
    public string Version => "1.0.0";
    public string Author => "Robuster Team";
    public string Description => "Изменяет компоновку вкладок «Главная» и «Серверы»: добавляет боковую панель с быстрым доступом.";

    public Task InitializeAsync(IAddonContext context, CancellationToken cancellationToken = default)
    {
        context.DecorateNavigationTab("home", page => Wrap(page, "Главная"));
        context.DecorateNavigationTab("servers", page => Wrap(page, "Серверы"));
        return Task.CompletedTask;
    }

    public Task ShutdownAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    private static object Wrap(object pageViewModel, string title)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,230") };

        var original = CreateOriginalView(pageViewModel);
        Grid.SetColumn(original, 0);

        var panel = new Border
        {
            Width = 230,
            Background = SideBackground,
            BorderBrush = SideBorder,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = BuildSidePanel(title)
        };
        Grid.SetColumn(panel, 1);

        grid.Children.Add(original);
        grid.Children.Add(panel);
        return grid;
    }

    private static StackPanel BuildSidePanel(string title)
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock
        {
            Text = "Page Sculptor",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = Ink
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"Компоновка вкладки «{title}» изменена дополнением лаунчера.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Ink
        });

        var quickNav = new StackPanel { Spacing = 6 };
        foreach (var link in "Серверы По адресу Модификации Настройки".Split(' '))
        {
            quickNav.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5),
                Background = QuickItemBackground,
                Child = new TextBlock { Text = link, FontSize = 11, Foreground = Ink }
            });
        }
        panel.Children.Add(quickNav);
        return panel;
    }

    private static Control CreateOriginalView(object pageViewModel) => pageViewModel switch
    {
        HomeViewModel vm => new HomeView { DataContext = vm },
        ServersViewModel vm => new ServersView { DataContext = vm },
        _ => new ContentControl { Content = pageViewModel }
    };
}
