using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Robuster.App.Controls;
using Robuster.App.Views;
using SkiaSharp;
using Xunit;

namespace Robuster.UiTests;

public sealed class DiagnosticsTests
{
    private static async Task PumpAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private static double EffectiveOpacity(Visual visual)
    {
        var opacity = 1.0;
        Visual? current = visual;
        while (current != null)
        {
            opacity *= current.Opacity;
            current = current.GetVisualParent();
        }
        return opacity;
    }

    [AvaloniaFact]
    public async Task NavTransition_FirstSwitchShowsNewPage()
    {
        var tcc = new TransitioningContentControl
        {
            PageTransition = new PageFadeTransition(),
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch
        };
        var window = new Window { Content = tcc, Width = 800, Height = 600 };
        window.Show();
        await PumpAsync();

        tcc.Content = new TextBlock { Text = "PAGE_ONE" };
        await PumpAsync();
        await Task.Delay(400);
        await PumpAsync();

        tcc.Content = new TextBlock { Text = "PAGE_TWO" };
        await Task.Delay(700);
        await PumpAsync();

        var texts = tcc.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Text is "PAGE_ONE" or "PAGE_TWO")
            .Select(t => $"{t.Text}:opacity={EffectiveOpacity(t):F2}")
            .ToArray();

        Assert.Contains(texts, t => t.StartsWith("PAGE_TWO") && !t.EndsWith("0,00") && !t.EndsWith("0.00"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task EditorCanvas_EraserClearsAlphaAndExports()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-editor-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var source = Path.Combine(directory, "source.png");
        var edited = Path.Combine(directory, "edited.png");

        using (var bitmap = new SKBitmap(200, 200))
        {
            using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(source);
            data.SaveTo(stream);
        }

        try
        {
            var editor = new ImageEditorCanvas { Width = 400, Height = 400 };
            var window = new Window { Content = editor, Width = 400, Height = 400 };
            window.Show();
            await PumpAsync();

            editor.Load(source);
            await PumpAsync();

            editor.Tool = EditorTool.Eraser;
            editor.BrushSize = 40;
            window.MouseDown(new Point(200, 200), MouseButton.Left);
            await PumpAsync();
            window.MouseUp(new Point(200, 200), MouseButton.Left);
            await PumpAsync();

            Assert.True(editor.CanUndo);
            editor.ExportEditedPng(edited);

            using var check = SKBitmap.Decode(edited);
            Assert.Equal(0, check.GetPixel(100, 100).Alpha);
            Assert.Equal(255, check.GetPixel(5, 5).Alpha);

            var crop = editor.GetCropRectPixels();
            Assert.NotNull(crop);
            Assert.True(crop!.Value.Width > 0);

            window.Close();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [AvaloniaFact]
    public async Task EditorOverlay_OpensInMainWindowAndSaves()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"robuster-overlay-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var source = Path.Combine(directory, "source.png");
        using (var bitmap = new SKBitmap(160, 160))
        {
            using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(source);
            data.SaveTo(stream);
        }

        using var context = new LauncherTestContext();
        var window = new MainWindow { DataContext = context.Main, Width = 1280, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var task = window.OpenImageEditorAsync(source);
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();

            var overlay = window.GetVisualDescendants().OfType<ImageEditorOverlay>().Single();
            Assert.True(overlay.IsEffectivelyVisible);

            var save = overlay.GetVisualDescendants().OfType<Button>()
                .First(b => b.Content is "Сохранить");
            save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            var result = await task;
            Assert.NotNull(result);
            Assert.True(File.Exists(result!.EditedPngPath));
            Assert.True(result.CropRect.Width > 0);
            Assert.False(overlay.IsEffectivelyVisible);
            File.Delete(result.EditedPngPath);
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, true);
        }
    }
}