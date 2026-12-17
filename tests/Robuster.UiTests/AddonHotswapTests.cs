using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Xunit;

namespace Robuster.UiTests;

public class AddonHotswapTests
{
    private const string CalculatorViewType = "Robuster.Addon.Calculator.CalculatorView";

    [AvaloniaFact]
    public async Task Addon_Tab_Appears_Disappears_And_Returns_Without_Restart()
    {
        using var context = new LauncherTestContext();
        await context.Addons.DiscoverAndLoadAddonsAsync(InstallSampleAddon(context));

        var tab = context.Main.NavigationItems.Single(item => item.Id == "calculator");
        context.Main.SelectNavigationItem(tab);
        Assert.Equal(CalculatorViewType, context.Main.CurrentPage.GetType().FullName);

        await context.Addons.SetEnabledAsync("robuster.addon.calculator", false);

        Assert.DoesNotContain(context.Main.NavigationItems, item => item.Id == "calculator");
        Assert.NotEqual(CalculatorViewType, context.Main.CurrentPage.GetType().FullName);
        Assert.Equal("home", context.Main.SelectedNavigationItem?.Id);

        await context.Addons.SetEnabledAsync("robuster.addon.calculator", true);

        tab = context.Main.NavigationItems.Single(item => item.Id == "calculator");
        context.Main.SelectNavigationItem(tab);
        Assert.Equal(CalculatorViewType, context.Main.CurrentPage.GetType().FullName);
    }

    [AvaloniaFact]
    public async Task Addons_List_Follows_Rescan_And_Toggle()
    {
        using var context = new LauncherTestContext();
        var hub = context.CreateModsHub();
        hub.SelectedSubTab = 2;
        Assert.Empty(hub.Addons.Items);

        await context.Addons.DiscoverAndLoadAddonsAsync(InstallSampleAddon(context));
        Dispatcher.UIThread.RunJobs();

        var item = Assert.Single(hub.Addons.Items);
        Assert.True(item.IsEnabled);
        Assert.True(item.IsInitialized);
        Assert.Contains("вкладок: 1", item.ContributionsDisplay);

        item.ToggleEnabledCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        item = Assert.Single(hub.Addons.Items);
        Assert.False(item.IsEnabled);
        Assert.False(item.IsInitialized);
        Assert.Equal("ВЫКЛ", item.StateDisplay);
        Assert.Contains("вкладок: 1", item.ContributionsDisplay);
        Assert.DoesNotContain(context.Main.NavigationItems, navigation => navigation.Id == "calculator");

        item.ToggleEnabledCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        item = Assert.Single(hub.Addons.Items);
        Assert.True(item.IsInitialized);
        Assert.Contains(context.Main.NavigationItems, navigation => navigation.Id == "calculator");
    }

    [AvaloniaFact]
    public void Mods_Hub_Switches_SubTabs_By_Click()
    {
        using var context = new LauncherTestContext();
        var hub = context.CreateModsHub();
        var view = new ModsHubView { DataContext = hub };
        var window = new Window { Width = 1100, Height = 700, Content = view };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var tabs = view.GetVisualDescendants().OfType<ToggleButton>().Where(tab => tab.Classes.Contains("subTab")).ToList();
            Assert.Equal(3, tabs.Count);
            Assert.Equal([true, false, false], Checked(tabs));
            Assert.Single(view.GetVisualDescendants().OfType<ModsView>());

            Click(window, tabs[2]);

            Assert.Equal(2, hub.SelectedSubTab);
            Assert.Equal([false, false, true], Checked(tabs));
            Assert.Single(view.GetVisualDescendants().OfType<AddonsView>());

            Click(window, tabs[1]);

            Assert.Equal(1, hub.SelectedSubTab);
            Assert.Equal([false, true, false], Checked(tabs));
            Assert.Single(view.GetVisualDescendants().OfType<ResourcePacksView>());
        }
        finally
        {
            window.Close();
        }
    }

    private static readonly Lazy<string> AddonDirectory = new(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-ui-addons-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "SampleAddons", "Robuster.Addon.Calculator.dll"),
            Path.Combine(directory, "Robuster.Addon.Calculator.dll"));
        return directory;
    });

    private static string InstallSampleAddon(LauncherTestContext context) => AddonDirectory.Value;

    private static bool[] Checked(IEnumerable<ToggleButton> tabs) => tabs.Select(tab => tab.IsChecked == true).ToArray();

    private static void Click(Window window, Control control)
    {
        Dispatcher.UIThread.RunJobs();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
