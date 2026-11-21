using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Robuster.App.Services;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Robuster.Core.Storage;
using Xunit;

namespace Robuster.UiTests;

public sealed class AssistantUiTests
{
    [Fact]
    public async Task AssistantSettingPersistsBetweenViewModels()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-assistant-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var database = new DatabaseService(Path.Combine(directory, "launcher.db"));
        await database.InitializeAsync();
        var config = new ConfigRepository(database);

        var first = new AssistantViewModel(config) { IsEnabled = false };

        for (var attempt = 0; attempt < 50 && await config.GetValueAsync("assistant.enabled", true); attempt++)
            await Task.Delay(20);

        Assert.False(await config.GetValueAsync("assistant.enabled", true));

        var second = new AssistantViewModel(config);
        Assert.False(second.IsEnabled);
        Assert.False(second.ShowFab);
        Assert.False(second.ShowPanel);
    }

    [AvaloniaFact]
    public void SettingsToggleHidesAndShowsAssistant()
    {
        using var context = new LauncherTestContext();
        Loc.SetLanguage(Loc.Russian);
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            context.Main.SelectNavigationItem(context.Main.NavigationItems.First(item => item.Id == "settings"));
            Dispatcher.UIThread.RunJobs();
            Capture(window, "assistant-settings");

            var settings = Assert.IsType<SettingsViewModel>(context.Main.CurrentPage);
            Assert.True(settings.IsAssistantEnabled);

            settings.SelectMiscTab();
            Dispatcher.UIThread.RunJobs();
            Capture(window, "assistant-settings-misc");

            settings.SelectThemeTab();
            Dispatcher.UIThread.RunJobs();
            Capture(window, "theme-settings");

            context.Main.Assistant.IsOpen = true;
            Dispatcher.UIThread.RunJobs();

            settings.IsAssistantEnabled = false;
            Dispatcher.UIThread.RunJobs();

            Assert.False(context.Main.Assistant.IsEnabled);
            Assert.False(context.Main.Assistant.IsOpen);

            var overlay = window.GetVisualDescendants().OfType<AssistantOverlay>().Single();
            var fab = overlay.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Classes.Contains("assistantFab"));
            Assert.False(fab.IsEffectivelyVisible);

            settings.IsAssistantEnabled = true;
            Dispatcher.UIThread.RunJobs();

            Assert.True(context.Main.Assistant.IsEnabled);
            Assert.True(fab.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }
    [AvaloniaFact]
    public void AssistantFabFocusDoesNotDrawSquare()
    {
        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main, Width = 1280, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var overlay = window.GetVisualDescendants().OfType<AssistantOverlay>().Single();
            var fab = overlay.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Classes.Contains("assistantFab"));

            fab.Focus(NavigationMethod.Tab);
            Dispatcher.UIThread.RunJobs();

            var presenter = fab.GetVisualDescendants().OfType<ContentPresenter>().First();
            Assert.Equal(0, presenter.BorderThickness.Top);
            Capture(window, "assistant-fab-focus");

            var point = fab.TranslatePoint(new Point(fab.Bounds.Width / 2, fab.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point);
            Dispatcher.UIThread.RunJobs();
            Capture(window, "assistant-fab-hover");

            window.MouseDown(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Capture(window, "assistant-fab-pressed");
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AssistantPanelOpensAnswersAndFitsWindow()
    {
        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            foreach (var (width, height) in new[] { (1280, 820), (1000, 650) })
            {
                window.Width = width;
                window.Height = height;
                Dispatcher.UIThread.RunJobs();

                var assistant = context.Main.Assistant;
                assistant.IsOpen = false;
                Dispatcher.UIThread.RunJobs();

                var overlay = window.GetVisualDescendants().OfType<AssistantOverlay>().Single();
                var fab = overlay.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Classes.Contains("assistantFab"));
                Assert.True(fab.IsEffectivelyVisible);
                Assert.NotNull(fab.Command);

                Capture(window, $"assistant-closed-{width}");

                Click(window, fab);
                Assert.True(assistant.IsOpen);
                Dispatcher.UIThread.RunJobs();

                var close = overlay.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Classes.Contains("assistantClose"));
                Assert.NotNull(close.Command);
                close.Command.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.False(assistant.IsOpen);

                assistant.IsOpen = true;
                Dispatcher.UIThread.RunJobs();

                var panel = overlay.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Classes.Contains("assistantPanel"));

                Assert.True(panel.IsEffectivelyVisible);
                Assert.True(panel.Bounds.Width > 300 && panel.Bounds.Height > 350);

                var chips = overlay.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Classes.Contains("assistantChip"))
                    .ToList();
                Assert.Equal(4, chips.Count);
                Assert.All(chips, chip => Assert.NotNull(chip.Command));

                var top = panel.TranslatePoint(default, window)!.Value;
                Assert.True(top.Y >= -1, $"Assistant panel starts above the window: {top.Y}");
                Assert.True(top.Y + panel.Bounds.Height <= height + 1,
                    $"Assistant panel extends below the window: {top.Y + panel.Bounds.Height} > {height}");

                await Task.Delay(60);
                Dispatcher.UIThread.RunJobs();
                Capture(window, $"assistant-open-{width}");
            }

            var viewModel = context.Main.Assistant;
            viewModel.InputText = "Как включить чит?";
            viewModel.AskCommand.Execute(null);
            await Task.Delay(550);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(viewModel.Messages, message => !message.IsUser && message.Text.Contains("Модификации"));
            Assert.False(viewModel.IsTyping);
            Capture(window, "assistant-answer");
        }
        finally
        {
            window.Close();
        }
    }

    private static void Click(Window window, Control control)
    {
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
        var output = Environment.GetEnvironmentVariable("ROBUSTER_UI_ARTIFACTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        bitmap.Save(Path.Combine(output, name + ".png"));
    }
}