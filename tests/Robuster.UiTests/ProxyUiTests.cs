using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;
using Xunit;

namespace Robuster.UiTests;

public sealed class ProxyUiTests
{
    [AvaloniaFact]
    public async Task ProxyToolOpensSavesAndRenders()
    {
        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main, Width = 1280, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "tools"));
            Dispatcher.UIThread.RunJobs();

            var tools = Assert.IsType<ToolsViewModel>(context.Main.CurrentPage);
            Assert.Contains(tools.Tools, tool => tool.Id == "proxy");

            tools.OpenTool("proxy");
            Dispatcher.UIThread.RunJobs();

            Assert.True(tools.IsProxyToolSelected);
            Assert.False(tools.IsContentToolSelected);

            var proxy = tools.Proxy;
            proxy.IsEnabled = true;
            proxy.SelectedKind = "HTTP";
            proxy.Host = "127.0.0.1";
            proxy.Port = "8080";
            proxy.Username = "user";
            proxy.Password = "pass";

            await proxy.ApplyCommand.ExecuteAsync(null);

            Assert.False(proxy.HasError);
            Assert.Contains("включ", proxy.StatusMessage, StringComparison.OrdinalIgnoreCase);

            var saved = new ProxySettingsService(new ConfigRepository(context.Database));
            // A profile the player switched on has to survive a restart; forcing it off here is what
            // used to kill the connection to servers until it was re-applied by hand.
            Assert.True(saved.Current.Enabled);
            Assert.Equal("127.0.0.1", saved.Current.Host);
            Assert.Equal(8080, saved.Current.Port);
            Assert.Equal("user", saved.Current.Username);

            Capture(window, "proxy-tools");
        }
        finally
        {
            window.Close();
        }
    }

    private static void Capture(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        var output = Environment.GetEnvironmentVariable("ROBUSTER_UI_ARTIFACTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        bitmap.Save(Path.Combine(output, name + ".png"));
    }
}