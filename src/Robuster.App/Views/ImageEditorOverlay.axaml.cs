using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Robuster.App.Controls;

namespace Robuster.App.Views;

public sealed record ImageEditResult(string EditedPngPath, Rect CropRect);

public partial class ImageEditorOverlay : UserControl
{
    private Action<ImageEditResult?>? _onClosed;

    public ImageEditorOverlay()
    {
        InitializeComponent();
        EditorCanvas.Changed += UpdateUndo;
        SizeSlider.ValueChanged += (_, e) => EditorCanvas.BrushSize = e.NewValue;
    }

    public void Open(string imagePath, Action<ImageEditResult?> onClosed)
    {
        _onClosed = onClosed;
        try
        {
            EditorCanvas.Load(imagePath);
            EditorCanvas.BrushSize = SizeSlider.Value;
            SetTool(EditorTool.Crop);
            UpdateUndo();
            IsVisible = true;
        }
        catch
        {
            Finish(null);
        }
    }

    private void SetTool(EditorTool tool)
    {
        EditorCanvas.Tool = tool;
        ToolCrop.Classes.Set("selected", tool == EditorTool.Crop);
        ToolBrush.Classes.Set("selected", tool == EditorTool.Brush);
        ToolEraser.Classes.Set("selected", tool == EditorTool.Eraser);
    }

    private void UpdateUndo() => UndoButton.IsEnabled = EditorCanvas.CanUndo;

    private void ToolCrop_Click(object? sender, RoutedEventArgs e) => SetTool(EditorTool.Crop);
    private void ToolBrush_Click(object? sender, RoutedEventArgs e) => SetTool(EditorTool.Brush);
    private void ToolEraser_Click(object? sender, RoutedEventArgs e) => SetTool(EditorTool.Eraser);

    private void Swatch_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
            EditorCanvas.BrushColor = Color.Parse(tag);
    }

    private void Undo_Click(object? sender, RoutedEventArgs e)
    {
        EditorCanvas.Undo();
        UpdateUndo();
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        var crop = EditorCanvas.GetCropRectPixels();
        if (crop is not { } rect)
        {
            Finish(null);
            return;
        }

        try
        {
            var temp = Path.Combine(Path.GetTempPath(), $"robuster-edit-{Guid.NewGuid():N}.png");
            EditorCanvas.ExportEditedPng(temp);
            Finish(new ImageEditResult(temp, rect));
        }
        catch
        {
            Finish(null);
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Finish(null);

    private void Finish(ImageEditResult? result)
    {
        IsVisible = false;
        var callback = _onClosed;
        _onClosed = null;
        callback?.Invoke(result);
    }
}