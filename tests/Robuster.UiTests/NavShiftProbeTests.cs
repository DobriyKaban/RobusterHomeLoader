using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Robuster.App.ViewModels;
using Robuster.App.Views;
using Xunit;

namespace Robuster.UiTests;

public sealed class NavShiftProbeTests
{
    [AvaloniaFact]
    public void NavLabelBoundsMustNotChangeOnHover()
    {
        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("navItem"));
            var vm = Assert.IsType<NavigationItemViewModel>(button.DataContext);
            var label = button.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == vm.NavigationLabel);

            Dispatcher.UIThread.RunJobs();
            var before = Track(window, button, label);

            var hover = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseMove(hover);
            Dispatcher.UIThread.RunJobs();
            var during = Track(window, button, label);

            window.MouseMove(new Point(hover.X, window.Bounds.Height * 0.5));
            Dispatcher.UIThread.RunJobs();
            var after = Track(window, button, label);

            Assert.Equal(before.LabelOrigin, during.LabelOrigin);
            Assert.Equal(before.LabelOrigin, after.LabelOrigin);
            Assert.Equal(before.LabelSize, during.LabelSize);
            Assert.Equal(before.LabelSize, after.LabelSize);
            Assert.Equal(before.PresenterOrigin, during.PresenterOrigin);
            Assert.Equal(before.PresenterOrigin, after.PresenterOrigin);
        }
        finally { window.Close(); }
    }

    private static (Point LabelOrigin, Size LabelSize, Point PresenterOrigin, string Extra) Track(
        Window window, Button button, TextBlock label)
    {
        var labelOrigin = label.TranslatePoint(default, window)!.Value;
        var presenter = button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First();
        var origin = presenter.TranslatePoint(default, window)!.Value;
        var run = label.TextLayout is null ? "null" : $"{label.TextLayout.WidthIncludingTrailingWhitespace:F4}";
        return (labelOrigin, label.Bounds.Size, origin, $"runWidth={run} hover={button.IsPointerOver}");
    }
}
