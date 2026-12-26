using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Robuster.App.Services;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Robuster.Core.Storage;
using Robuster.Engine;
using Robuster.Modding;
using Xunit;

namespace Robuster.UiTests;

public sealed class ReleaseReadinessTests
{
    [Fact]
    public void SingleInstanceBridge_ExtractServerUri_ParsesSupportedSchemesOnly()
    {
        Assert.Equal("ss14://play.example.com:1212",
            SingleInstanceBridge.ExtractServerUri(["--debug", "\"ss14://play.example.com:1212\""]));
        Assert.Equal("ss14s://hub.spacestories.club/core",
            SingleInstanceBridge.ExtractServerUri(["  ss14s://hub.spacestories.club/core  "]));
        Assert.Null(SingleInstanceBridge.ExtractServerUri(["--debug", "https://example.com"]));
    }

    [AvaloniaFact]
    public void ResourcePacksViewModel_PersistsEnabledStateAndPriorityOrder()
    {
        using var context = new LauncherTestContext();
        context.AddPack("pack-a", "Alpha Pack");
        context.AddPack("pack-b", "Beta Pack");

        var config = new ConfigRepository(context.Database);
        var manager1 = new ResourcePackManager();
        var vm1 = new ResourcePacksViewModel(manager1, context.PacksDirectory, config);

        Assert.Equal(2, vm1.Packs.Count);
        var first = vm1.Packs[0];
        var second = vm1.Packs[1];
        first.IsEnabled = false;
        vm1.MoveUpCommand.Execute(second);

        var manager2 = new ResourcePackManager();
        var vm2 = new ResourcePacksViewModel(manager2, context.PacksDirectory, config);

        Assert.Equal(2, vm2.Packs.Count);
        Assert.Equal(second.Id, vm2.Packs[0].Id);
        Assert.Equal(first.Id, vm2.Packs[1].Id);
        Assert.True(vm2.Packs[0].IsEnabled);
        Assert.False(vm2.Packs[1].IsEnabled);
    }

    [AvaloniaFact]
    public void SettingsAndModsUi_ExposeProtocolAndRuntimeFallbackDiagnostics()
    {
        using var context = new LauncherTestContext();
        var config = new ConfigRepository(context.Database);

        var settings = new SettingsViewModel(config);
        Assert.Equal(OperatingSystem.IsWindows(), settings.IsProtocolSupported);
        Assert.False(string.IsNullOrWhiteSpace(settings.ProtocolStatusText));

        var mods = context.CreateMods(config);
        mods.SelectRuntimeModeCommand.Execute(null);
        Assert.True(mods.IsRuntimeMode);
        if (!mods.IsInjectorReady)
        {
            Assert.False(string.IsNullOrWhiteSpace(mods.InjectorDiagnosticsHint));
            Assert.True(mods.ShowPreloadFallbackButton);
        }

        var window = new MainWindow { DataContext = context.Main, Width = 1280, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            context.Main.HandleExternalUri("invalid://ignored");
            Assert.NotEqual("Подключение по ссылке invalid://ignored…", context.Main.StatusText);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ServersViewModel_LoadsDescriptionAndSanitizedHyperlinksOnSelect()
    {
        using var context = new LauncherTestContext();
        var serversVm = new ServersViewModel(context.Hub, context.Favorites, _ => { });

        for (var i = 0; i < 40 && serversVm.FilteredServers.Count == 0; i++)
            await Task.Delay(25);

        Assert.NotEmpty(serversVm.FilteredServers);
        var selected = serversVm.SelectedServer;
        Assert.NotNull(selected);

        for (var i = 0; i < 40 && !selected!.IsDetailsLoaded; i++)
            await Task.Delay(25);

        Assert.True(selected!.IsDetailsLoaded);
        Assert.Contains("Спокойный сервер", selected.DisplayDescription);
        Assert.True(selected.HasLinks);
        Assert.Contains(selected.Links, l => l.IconKey == "discord" && l.Label == "Discord");
        Assert.Contains(selected.Links, l => l.IconKey == "github" && l.Label == "GitHub");
        Assert.Contains(selected.Links, l => l.IconKey == "wiki" && l.Url.StartsWith("https://wiki.station.example", StringComparison.Ordinal));
        Assert.DoesNotContain(selected.Links, l => l.Url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase));
    }
}

