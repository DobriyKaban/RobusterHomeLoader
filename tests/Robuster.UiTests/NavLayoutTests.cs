using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Robuster.Extensibility;
using Xunit;

namespace Robuster.UiTests;

public class NavLayoutTests
{
    [AvaloniaFact]
    public void Moving_Tab_Reorders_Navigation_And_Persists()
    {
        using var context = new LauncherTestContext();
        var count = context.Main.NavigationItems.Count;
        var originalFirst = context.Main.NavigationItems[0].Id;

        context.Main.MoveNavigationTab("settings", 0);

        Assert.Equal(count, context.Main.NavigationItems.Count);
        Assert.Equal("settings", context.Main.NavigationItems[0].Id);
        Assert.Equal("settings", context.Shell.TabOrder[0]);
        Assert.DoesNotContain(originalFirst, context.Shell.TabOrder.Take(1));
    }

    [AvaloniaFact]
    public void Shell_Position_Change_Updates_ViewModel_And_Publishes()
    {
        using var context = new LauncherTestContext();
        NavLayoutChangedEvent? received = null;
        context.Addons.EventBus.Subscribe<NavLayoutChangedEvent>(e => received = e);

        context.Shell.Position = NavPanelPosition.Right;

        Assert.Equal(NavPanelPosition.Right, context.Main.NavPosition);
        Assert.NotNull(received);
        Assert.Equal(NavPanelPosition.Right, received.Position);
    }

    [AvaloniaFact]
    public void Page_Decorator_Wraps_Opened_Page()
    {
        using var context = new LauncherTestContext();
        var wrapper = new Border();
        context.Addons.SetNavigationDecorator("home", _ => wrapper);
        context.Main.ApplyAddonDecorators();

        context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "home"));

        Assert.Same(wrapper, context.Main.CurrentPage);
    }

    [AvaloniaFact]
    public void Window_Applies_Saved_Nav_Position()
    {
        using var context = new LauncherTestContext();
        context.Shell.Position = NavPanelPosition.Right;
        var window = new Robuster.App.Views.MainWindow { DataContext = context.Main };
        window.Show();
        try
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(Avalonia.Controls.Dock.Right, Avalonia.Controls.DockPanel.GetDock(window.FindControl<Avalonia.Controls.Border>("NavPanel")));
        }
        finally
        {
            window.Close();
        }
    }
}
