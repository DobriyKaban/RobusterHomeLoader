using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Robuster.App.Controls;

public enum EditorTool
{
    Crop,
    Brush,
    Eraser
}

/// <summary>
/// Paint-like editing surface: crop selection, brush and eraser strokes over the source image.
/// Strokes are committed to a Skia working bitmap; the eraser clears alpha (DestinationOut).
/// </summary>
public sealed class ImageEditorCanvas : Control
{
    private const int MaxWorkSide = 768;
    private const double HandleHitRadius = 10;
    private const double MinSelectionSide = 16;

    private SKBitmap? _source;
    private SKBitmap? _work;
    private Bitmap? _display;
    private readonly List<Stroke> _strokes = [];
    private Stroke? _live;

    private EditorTool _tool = EditorTool.Crop;
    private SKColor _brushColor = SKColors.White;
    private double _brushSize = 18;

    private Rect _selection;
    private Size _lastAreaSize;
    private DragMode _drag;
    private Point _dragStart;
    private Rect _dragStartSelection;

    public event Action? Changed;

    private enum DragMode
    {
        None, Move, New,
        ResizeTopLeft, ResizeTopRight, ResizeBottomLeft, ResizeBottomRight, Paint
    }

    private sealed class Stroke
    {
        public readonly SKPath Path = new();
        public SKColor Color;
        public float Size;
        public bool IsEraser;
        public bool HasPoint;
    }

    public EditorTool Tool
    {
        get => _tool;
        set { _tool = value; InvalidateVisual(); }
    }

    public Color BrushColor
    {
        get => new(_brushColor.Alpha, _brushColor.Red, _brushColor.Green, _brushColor.Blue);
        set { _brushColor = new SKColor(value.R, value.G, value.B, value.A); InvalidateVisual(); }
    }

    public double BrushSize
    {
        get => _brushSize;
        set { _brushSize = Math.Clamp(value, 2, 120); InvalidateVisual(); }
    }

    public bool CanUndo => _strokes.Count > 0;

    public void Load(string imagePath)
    {
        using var original = SKBitmap.Decode(imagePath)
            ?? throw new InvalidOperationException("Не удалось прочитать изображение.");

        var scale = Math.Min(1.0, (double)MaxWorkSide / Math.Max(original.Width, original.Height));
        var width = Math.Max(1, (int)Math.Round(original.Width * scale));
        var height = Math.Max(1, (int)Math.Round(original.Height * scale));

        _source?.Dispose();
        _source = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(_source))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(original,
                new SKRect(0, 0, original.Width, original.Height),
                new SKRect(0, 0, width, height));
        }

        foreach (var stroke in _strokes) stroke.Path.Dispose();
        _strokes.Clear();
        _live = null;
        RebuildWork();
        ResetSelection();
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (_strokes.Count == 0) return;
        var last = _strokes[^1];
        _strokes.RemoveAt(_strokes.Count - 1);
        last.Path.Dispose();
        RebuildWork();
        Changed?.Invoke();
    }

    public void ExportEditedPng(string path)
    {
        if (_work == null) throw new InvalidOperationException("Изображение не загружено.");
        using var image = SKImage.FromBitmap(_work);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    public Rect? GetCropRectPixels()
    {
        var rect = GetImageDisplayRect();
        if (_work == null || rect.Width <= 0) return null;

        var scale = _work.Width / rect.Width;
        var side = Math.Clamp(_selection.Width * scale, 1, Math.Min(_work.Width, _work.Height));
        var x = Math.Clamp((_selection.X - rect.X) * scale, 0, _work.Width - side);
        var y = Math.Clamp((_selection.Y - rect.Y) * scale, 0, _work.Height - side);
        return new Rect(x, y, side, side);
    }

    private void RebuildWork()
    {
        if (_source == null) return;
        _work?.Dispose();
        _work = _source.Copy();
        using (var canvas = new SKCanvas(_work))
        {
            foreach (var stroke in _strokes)
                DrawStroke(canvas, stroke);
        }
        RegenerateDisplay();
        InvalidateVisual();
    }

    private static void DrawStroke(SKCanvas canvas, Stroke stroke)
    {
        using var paint = new SKPaint
        {
            Color = stroke.IsEraser ? SKColors.White : stroke.Color,
            StrokeWidth = stroke.Size,
            IsStroke = true,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true,
            BlendMode = stroke.IsEraser ? SKBlendMode.DstOut : SKBlendMode.SrcOver
        };
        canvas.DrawPath(stroke.Path, paint);
    }

    private void RegenerateDisplay()
    {
        _display?.Dispose();
        _display = null;
        if (_work == null) return;
        using var image = SKImage.FromBitmap(_work);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream();
        data.SaveTo(stream);
        stream.Position = 0;
        _display = new Bitmap(stream);
    }

    private Rect GetImageDisplayRect()
    {
        var area = Bounds;
        if (_work == null || area.Width <= 0 || area.Height <= 0) return default;
        var scale = Math.Min(area.Width / _work.Width, area.Height / _work.Height);
        var width = _work.Width * scale;
        var height = _work.Height * scale;
        return new Rect((area.Width - width) / 2, (area.Height - height) / 2, width, height);
    }

    private Point DisplayToWork(Point display)
    {
        var rect = GetImageDisplayRect();
        if (_work == null || rect.Width <= 0) return default;
        var scale = _work.Width / rect.Width;
        return new Point((display.X - rect.X) * scale, (display.Y - rect.Y) * scale);
    }

    private void ResetSelection()
    {
        var rect = GetImageDisplayRect();
        if (rect.Width <= 0) return;
        var side = Math.Min(rect.Width, rect.Height);
        _selection = new Rect(rect.X + (rect.Width - side) / 2, rect.Y + (rect.Height - side) / 2, side, side);
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && _drag == DragMode.None)
        {
            var size = Bounds.Size;
            if (size != _lastAreaSize)
            {
                _lastAreaSize = size;
                ResetSelection();
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = GetImageDisplayRect();
        if (rect.Width <= 0) return;

        if (_display != null)
        {
            context.DrawImage(_display,
                new Rect(0, 0, _display.PixelSize.Width, _display.PixelSize.Height), rect);
        }

        if (_live != null && _live.HasPoint)
            DrawLiveStroke(context, rect);

        DrawSelection(context);
    }

    private void DrawLiveStroke(DrawingContext context, Rect rect)
    {
        if (_work == null || _live == null) return;
        var scale = rect.Width / _work.Width;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var first = true;
            foreach (var point in _livePoints)
            {
                var display = new Point(rect.X + point.X * scale, rect.Y + point.Y * scale);
                if (first) { ctx.BeginFigure(display, false); first = false; }
                else ctx.LineTo(display);
            }
        }

        var width = Math.Max(1, _live.Size * scale);
        if (_live.IsEraser)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), width)
            {
                LineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            context.DrawGeometry(null, pen, geometry);
        }
        else
        {
            var color = _live.Color;
            var brush = new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
            var pen = new Pen(brush, width) { LineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            context.DrawGeometry(null, pen, geometry);
        }
    }

    private readonly List<SKPoint> _livePoints = [];

    private void DrawSelection(DrawingContext context)
    {
        var border = new Pen(new SolidColorBrush(Color.Parse("#BCA0EE")), 2);
        context.DrawRectangle(null, border, _selection);

        var circle = new EllipseGeometry(_selection);
        var dashed = new Pen(new SolidColorBrush(Color.FromArgb(200, 188, 160, 238)), 1.5)
        {
            DashStyle = new DashStyle([4, 3], 0)
        };
        context.DrawGeometry(null, dashed, circle);

        var handleBrush = new SolidColorBrush(Color.Parse("#BCA0EE"));
        foreach (var corner in new[]
        {
            new Point(_selection.Left, _selection.Top),
            new Point(_selection.Right, _selection.Top),
            new Point(_selection.Left, _selection.Bottom),
            new Point(_selection.Right, _selection.Bottom)
        })
        {
            context.DrawEllipse(handleBrush, null, corner, 5, 5);
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        var rect = GetImageDisplayRect();
        if (rect.Width <= 0) return;
        var pos = point.Position;

        if (_tool == EditorTool.Crop)
        {
            if (Near(pos, _selection.Left, _selection.Top)) _drag = DragMode.ResizeTopLeft;
            else if (Near(pos, _selection.Right, _selection.Top)) _drag = DragMode.ResizeTopRight;
            else if (Near(pos, _selection.Left, _selection.Bottom)) _drag = DragMode.ResizeBottomLeft;
            else if (Near(pos, _selection.Right, _selection.Bottom)) _drag = DragMode.ResizeBottomRight;
            else if (_selection.Contains(pos)) _drag = DragMode.Move;
            else _drag = DragMode.New;
            _dragStart = pos;
            _dragStartSelection = _selection;
        }
        else
        {
            _drag = DragMode.Paint;
            _live = new Stroke
            {
                Color = _brushColor,
                IsEraser = _tool == EditorTool.Eraser,
                Size = (float)(_brushSize * (_work!.Width / rect.Width))
            };
            _livePoints.Clear();
            AddLivePoint(pos);
        }

        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_drag == DragMode.None) return;
        var rect = GetImageDisplayRect();
        if (rect.Width <= 0) return;
        var pos = e.GetPosition(this);

        if (_drag == DragMode.Paint)
        {
            AddLivePoint(pos);
            InvalidateVisual();
            return;
        }

        switch (_drag)
        {
            case DragMode.Move:
            {
                var side = _dragStartSelection.Width;
                var x = Math.Clamp(_dragStartSelection.X + pos.X - _dragStart.X, rect.Left, rect.Right - side);
                var y = Math.Clamp(_dragStartSelection.Y + pos.Y - _dragStart.Y, rect.Top, rect.Bottom - side);
                _selection = new Rect(x, y, side, side);
                break;
            }
            case DragMode.New:
            {
                var anchor = new Point(Math.Clamp(_dragStart.X, rect.Left, rect.Right), Math.Clamp(_dragStart.Y, rect.Top, rect.Bottom));
                _selection = SquareFromFixed(anchor, pos, rect);
                break;
            }
            case DragMode.ResizeTopLeft:
                _selection = SquareFromFixed(new Point(_dragStartSelection.Right, _dragStartSelection.Bottom), pos, rect);
                break;
            case DragMode.ResizeTopRight:
                _selection = SquareFromFixed(new Point(_dragStartSelection.Left, _dragStartSelection.Bottom), pos, rect);
                break;
            case DragMode.ResizeBottomLeft:
                _selection = SquareFromFixed(new Point(_dragStartSelection.Right, _dragStartSelection.Top), pos, rect);
                break;
            case DragMode.ResizeBottomRight:
                _selection = SquareFromFixed(new Point(_dragStartSelection.Left, _dragStartSelection.Top), pos, rect);
                break;
        }
        InvalidateVisual();
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_drag == DragMode.None) return;
        if (_drag == DragMode.Paint && _live != null)
        {
            if (_live.HasPoint)
            {
                _strokes.Add(_live);
                _live = null;
                _livePoints.Clear();
                RebuildWork();
                Changed?.Invoke();
            }
            else
            {
                _live.Path.Dispose();
                _live = null;
                _livePoints.Clear();
            }
        }
        _drag = DragMode.None;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    private void AddLivePoint(Point display)
    {
        if (_live == null || _work == null) return;
        var work = DisplayToWork(display);
        var skPoint = new SKPoint((float)work.X, (float)work.Y);
        if (!_live.HasPoint)
        {
            _live.Path.MoveTo(skPoint);
            _live.Path.LineTo(skPoint);
            _live.HasPoint = true;
        }
        else
        {
            _live.Path.LineTo(skPoint);
        }
        _livePoints.Add(skPoint);
    }

    private static bool Near(Point pos, double x, double y)
        => Math.Abs(pos.X - x) <= HandleHitRadius && Math.Abs(pos.Y - y) <= HandleHitRadius;

    private static Rect SquareFromFixed(Point fixedCorner, Point moving, Rect bounds)
    {
        var dirX = moving.X >= fixedCorner.X ? 1 : -1;
        var dirY = moving.Y >= fixedCorner.Y ? 1 : -1;
        var maxX = dirX > 0 ? bounds.Right - fixedCorner.X : fixedCorner.X - bounds.Left;
        var maxY = dirY > 0 ? bounds.Bottom - fixedCorner.Y : fixedCorner.Y - bounds.Top;
        var side = Math.Max(Math.Abs(moving.X - fixedCorner.X), Math.Abs(moving.Y - fixedCorner.Y));
        side = Math.Clamp(side, MinSelectionSide, Math.Max(MinSelectionSide, Math.Min(maxX, maxY)));
        var x = dirX > 0 ? fixedCorner.X : fixedCorner.X - side;
        var y = dirY > 0 ? fixedCorner.Y : fixedCorner.Y - side;
        return new Rect(x, y, side, side);
    }

    public ImageEditorCanvas()
    {
        AddHandler(PointerPressedEvent, OnPointerPressed, handledEventsToo: false);
        AddHandler(PointerMovedEvent, OnPointerMoved, handledEventsToo: false);
        AddHandler(PointerReleasedEvent, OnPointerReleased, handledEventsToo: false);
        ClipToBounds = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _source?.Dispose();
        _work?.Dispose();
        _display?.Dispose();
        foreach (var stroke in _strokes) stroke.Path.Dispose();
        _source = null;
        _work = null;
        _display = null;
        _strokes.Clear();
    }
}