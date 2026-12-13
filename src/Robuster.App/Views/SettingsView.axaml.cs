using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Robuster.App.Services;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private async void PickParticleImages_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel viewModel) return;
        if (TopLevel.GetTopLevel(this) is not { StorageProvider: { } storage }) return;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите картинки для фона",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Изображения")
                {
                    Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"]
                }
            ]
        });

        var paths = files
            .Select(file => file.TryGetLocalPath())
            .Where(path => path != null)
            .Cast<string>()
            .ToArray();

        if (paths.Length == 0) return;

        if (viewModel.IsManualCrop)
        {
            if (TopLevel.GetTopLevel(this) is not MainWindow owner) return;
            foreach (var path in paths)
            {
                var result = await owner.OpenImageEditorAsync(path);
                if (result == null) continue;
                viewModel.AddCroppedParticleImage(result.EditedPngPath, result.CropRect);
                TryDelete(result.EditedPngPath);
            }
            return;
        }

        await viewModel.AddParticleImagesAsync(paths);
    }

    private async void ParticleThumb_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: ParticleImageItem item }) return;
        if (DataContext is not SettingsViewModel viewModel) return;
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
        if (TopLevel.GetTopLevel(this) is not MainWindow owner) return;

        e.Handled = true;
        var sourcePath = ParticleAssets.GetSourceForCrop(item.Path);
        var result = await owner.OpenImageEditorAsync(sourcePath);
        if (result == null) return;
        viewModel.ApplyManualCrop(item.Path, result.EditedPngPath, result.CropRect);
        TryDelete(result.EditedPngPath);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}