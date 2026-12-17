using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class ToolsView : UserControl
{
    private ContentDecompileViewModel? _decompile;

    public ToolsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_decompile != null) _decompile.PropertyChanged -= OnDecompilePropertyChanged;
        _decompile = (DataContext as ToolsViewModel)?.ContentDecompile;
        if (_decompile != null) _decompile.PropertyChanged += OnDecompilePropertyChanged;
    }

    private void OnDecompilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ContentDecompileViewModel.SelectedFile)) return;
        if (_decompile?.SelectedFile == null) return;
        Dispatcher.UIThread.Post(() => AnimateEntrance(PreviewHost));
    }

    private static void AnimateEntrance(Control target)
    {
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(200),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 0.0),
                        new Setter(TranslateTransform.YProperty, 8.0)
                    }
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 1.0),
                        new Setter(TranslateTransform.YProperty, 0.0)
                    }
                }
            }
        };
        _ = animation.RunAsync(target);
    }

    private async void ExportFile_Click(object? sender, RoutedEventArgs e)
    {
        if (_decompile?.SelectedFile == null || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;

        var suggestion = string.IsNullOrEmpty(_decompile.SelectedFile.Name) ? "file.bin" : _decompile.SelectedFile.Name;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestion,
            Title = "Export content file"
        });
        if (file == null) return;

        var data = await _decompile.ReadSelectedFileBytesAsync();
        if (data == null) return;

        await using var stream = await file.OpenWriteAsync();
        stream.SetLength(0);
        await stream.WriteAsync(data);
        await stream.FlushAsync();
        _decompile.MarkFileExported(file.Path.ToString());
    }

    private async void ExportVersion_Click(object? sender, RoutedEventArgs e)
    {
        if (_decompile?.SelectedVersion == null || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;

        var folder = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Export content version",
            AllowMultiple = false
        });
        if (folder.Count == 0) return;

        await _decompile.ExportVersionToAsync(folder[0].Path.LocalPath);
    }

    private async void CopySelectedFilePath_Click(object? sender, RoutedEventArgs e)
    {
        var path = _decompile?.SelectedFile?.Path;
        if (!string.IsNullOrEmpty(path) && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(path);
    }

    private async void CopyPreviewText_Click(object? sender, RoutedEventArgs e)
    {
        var text = _decompile?.PreviewText;
        if (!string.IsNullOrEmpty(text) && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    private async void CopyCredentialsToken_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolsViewModel vm && vm.Credentials.SelectedAccount?.Account.Token is { } token
            && !string.IsNullOrEmpty(token) && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(token);
    }

    private async void CopyCredentialsPassword_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolsViewModel vm && vm.Credentials.SelectedAccount?.Account.SavedPassword is { } pwd
            && !string.IsNullOrEmpty(pwd) && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(pwd);
    }
}
