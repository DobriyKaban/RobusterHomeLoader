using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Robuster.App.Controls;

public class AnimatedSprite : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<AnimatedSprite, IImage?>(nameof(Source));

    public static readonly StyledProperty<int> CellWidthProperty =
        AvaloniaProperty.Register<AnimatedSprite, int>(nameof(CellWidth), 32);

    public static readonly StyledProperty<int> CellHeightProperty =
        AvaloniaProperty.Register<AnimatedSprite, int>(nameof(CellHeight), 32);

    public static readonly StyledProperty<int> FramesProperty =
        AvaloniaProperty.Register<AnimatedSprite, int>(nameof(Frames), 1);

    public static readonly StyledProperty<int> DirectionsProperty =
        AvaloniaProperty.Register<AnimatedSprite, int>(nameof(Directions), 1);

    public static readonly StyledProperty<bool> AnimateProperty =
        AvaloniaProperty.Register<AnimatedSprite, bool>(nameof(Animate), true);

    public static readonly StyledProperty<int> DirectionProperty =
        AvaloniaProperty.Register<AnimatedSprite, int>(nameof(Direction), -1);

    public static readonly StyledProperty<bool> CycleDirectionsProperty =
        AvaloniaProperty.Register<AnimatedSprite, bool>(nameof(CycleDirections), true);

    public static readonly StyledProperty<bool> CheckerProperty =
        AvaloniaProperty.Register<AnimatedSprite, bool>(nameof(Checker), true);

    private static readonly IBrush CheckerBrushA = new SolidColorBrush(Color.Parse("#1F242D"));
    private static readonly IBrush CheckerBrushB = new SolidColorBrush(Color.Parse("#14181F"));

    private DispatcherTimer? _timer;
    private int _frame;
    private int _activeDirection;

    public IImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public int CellWidth { get => GetValue(CellWidthProperty); set => SetValue(CellWidthProperty, value); }
    public int CellHeight { get => GetValue(CellHeightProperty); set => SetValue(CellHeightProperty, value); }
    public int Frames { get => GetValue(FramesProperty); set => SetValue(FramesProperty, value); }
    public int Directions { get => GetValue(DirectionsProperty); set => SetValue(DirectionsProperty, value); }
    public bool Animate { get => GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }
    public int Direction { get => GetValue(DirectionProperty); set => SetValue(DirectionProperty, value); }
    public bool CycleDirections { get => GetValue(CycleDirectionsProperty); set => SetValue(CycleDirectionsProperty, value); }
    public bool Checker { get => GetValue(CheckerProperty); set => SetValue(CheckerProperty, value); }

    static AnimatedSprite()
    {
        SourceProperty.Changed.AddClassHandler<AnimatedSprite>((c, _) => c.Restart());
        FramesProperty.Changed.AddClassHandler<AnimatedSprite>((c, _) => c.Restart());
        DirectionsProperty.Changed.AddClassHandler<AnimatedSprite>((c, _) => c.Restart());
        AnimateProperty.Changed.AddClassHandler<AnimatedSprite>((c, _) => c.Restart());
        DirectionProperty.Changed.AddClassHandler<AnimatedSprite>((c, _) => c.Restart());
        CycleDirectionsProperty.Changed.AddClassHandler<AnimatedSprite>((c, _) => c.Restart());
        AffectsRender<AnimatedSprite>(CheckerProperty, CellWidthProperty, CellHeightProperty);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) => Restart();

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer?.Stop();
        _timer = null;
    }

    private void Restart()
    {
        _timer?.Stop();
        _timer = null;
        _frame = 0;
        _activeDirection = 0;
        InvalidateVisual();

        if (Source == null || !Animate) return;

        if (Frames > 1)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _timer.Tick += (_, _) => Advance();
            _timer.Start();
            return;
        }

        if (CycleDirections && Directions > 1 && Direction < 0)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(480)
            };
            _timer.Tick += (_, _) => Advance();
            _timer.Start();
        }
    }

    private void Advance()
    {
        if (Frames > 1)
        {
            _frame = (_frame + 1) % Frames;
            InvalidateVisual();
            return;
        }

        if (CycleDirections && Directions > 1 && Direction < 0)
        {
            _activeDirection = (_activeDirection + 1) % Directions;
            InvalidateVisual();
            return;
        }

        _timer?.Stop();
    }

    private Rect SourceRect()
    {
        var cols = Math.Max(1, Frames);
        var rows = Math.Max(1, Directions);
        if (Source is not Bitmap bmp) return default;

        var w = bmp.PixelSize.Width / (double)cols;
        var h = bmp.PixelSize.Height / (double)rows;
        var d = Direction >= 0 ? Math.Clamp(Direction, 0, rows - 1) : _activeDirection % rows;

        return new Rect(_frame * w, d * h, w, h);
    }

    public override void Render(DrawingContext context)
    {
        var dest = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (dest.Width < 1 || dest.Height < 1) return;

        if (Checker)
            FillChecker(context, dest);

        var src = Source;
        if (src == null) return;

        var crop = SourceRect();
        if (crop.Width < 1 || crop.Height < 1) return;

        var scale = Math.Min(dest.Width / crop.Width, dest.Height / crop.Height);
        var dw = crop.Width * scale;
        var dh = crop.Height * scale;
        var dx = dest.X + (dest.Width - dw) / 2;
        var dy = dest.Y + (dest.Height - dh) / 2;

        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(src, crop, new Rect(dx, dy, dw, dh));
        }
    }

    private static void FillChecker(DrawingContext context, Rect dest)
    {
        const double cell = 8d;
        var x0 = Math.Floor(dest.X / cell) * cell;
        var y0 = Math.Floor(dest.Y / cell) * cell;

        context.FillRectangle(CheckerBrushA, dest);
        for (double y = y0, row = 0; y < dest.Bottom; y += cell, row++)
        {
            for (double x = x0, col = 0; x < dest.Right; x += cell, col++)
            {
                if ((row + col) % 2 != 0) continue;
                var ix = Math.Max(x, dest.X);
                var iy = Math.Max(y, dest.Y);
                var ir = Math.Min(x + cell, dest.Right);
                var ib = Math.Min(y + cell, dest.Bottom);
                if (ir <= ix || ib <= iy) continue;
                context.FillRectangle(CheckerBrushB, new Rect(ix, iy, ir - ix, ib - iy));
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(Math.Min(availableSize.Width, CellWidth), Math.Min(availableSize.Height, CellHeight));
}

