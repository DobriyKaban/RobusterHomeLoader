using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Robuster.App.Services;

namespace Robuster.App.Controls;

public sealed class AmbientBackdrop : Control
{
    public static readonly StyledProperty<Color> SoulTintProperty =
        AvaloniaProperty.Register<AmbientBackdrop, Color>(nameof(SoulTint), Color.FromRgb(0xBC, 0xA0, 0xEE));

    public Color SoulTint
    {
        get => GetValue(SoulTintProperty);
        set => SetValue(SoulTintProperty, value);
    }

    private Color _lineColor = Color.FromRgb(0xBC, 0xA0, 0xEE);
    private IBrush? _nebulaBrush;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SoulTintProperty) return;
        _lineColor = SoulTint;
        _nebulaBrush = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(60, SoulTint.R, SoulTint.G, SoulTint.B), 0),
                new GradientStop(Color.FromArgb(0, SoulTint.R, SoulTint.G, SoulTint.B), 1)
            }
        };
    }

    private sealed class Soul
    {
        public double NormX { get; set; }
        public double NormY { get; set; }
        public double Size { get; set; }
        public double Brightness { get; set; } = 1.0;
        public double SpeedX { get; set; }
        public double SpeedY { get; set; }
        public double PhaseX { get; set; }
        public double PhaseY { get; set; }
        public double PulseSpeed { get; set; }
        public double PulsePhase { get; set; }
    }

    private sealed class ImageParticle
    {
        public double NormX { get; set; }
        public double Y { get; set; }
        public double Size { get; set; }
        public double SpeedY { get; set; }
        public double Rotation { get; set; }
        public double RotSpeed { get; set; }
        public int ImageIndex { get; set; }
        public double WobblePhase { get; set; }
        public double WobbleSpeed { get; set; }
    }

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _timer;
    private readonly List<Soul> _souls = [];
    private readonly List<Bitmap> _particleImages = [];
    private readonly List<ImageParticle> _imageParticles = [];
    private double _lastImageTime;
    private readonly Bitmap? _glow;

    public AmbientBackdrop()
    {
        _glow = TryLoadGlow();
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnTimerTick);
        InitializeSouls();
        ReloadImageParticles();
    }

    private static Bitmap? TryLoadGlow()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Robuster.App/Assets/glow.png"));
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private void InitializeSouls()
    {
        AddSoul(0.82, 0.14, 52, 1.05, 0.42, 0.35, 0.0, 1.2, 1.1, 0.5);
        AddSoul(0.12, 0.78, 46, 0.90, 0.38, 0.45, 2.1, 0.4, 0.90, 1.8);
        AddSoul(0.91, 0.38, 44, 0.85, 0.52, 0.31, 4.2, 2.5, 1.30, 2.7);
        AddSoul(0.24, 0.22, 40, 0.95, 0.32, 0.48, 1.5, 3.8, 0.85, 0.9);
        AddSoul(0.68, 0.86, 42, 0.90, 0.45, 0.37, 3.1, 1.9, 1.15, 3.4);
        AddSoul(0.07, 0.34, 36, 0.80, 0.29, 0.51, 0.8, 4.2, 1.00, 1.2);
        AddSoul(0.53, 0.09, 38, 0.85, 0.36, 0.41, 5.0, 0.7, 1.25, 4.1);
        AddSoul(0.78, 0.62, 34, 0.75, 0.48, 0.33, 2.7, 5.1, 1.05, 2.1);
        AddSoul(0.38, 0.91, 36, 0.80, 0.34, 0.46, 4.5, 2.9, 0.95, 0.3);
        AddSoul(0.94, 0.82, 40, 0.90, 0.41, 0.39, 1.9, 3.3, 1.20, 1.6);
        AddSoul(0.45, 0.52, 30, 0.70, 0.25, 0.28, 3.8, 1.1, 0.80, 3.9);
    }

    private void AddSoul(double nx, double ny, double size, double brightness,
        double sx, double sy, double px, double py, double ps, double pp)
    {
        _souls.Add(new Soul
        {
            NormX = nx,
            NormY = ny,
            Size = size,
            Brightness = brightness,
            SpeedX = sx,
            SpeedY = sy,
            PhaseX = px,
            PhaseY = py,
            PulseSpeed = ps,
            PulsePhase = pp
        });
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ParticleAssets.Changed += OnParticlesChanged;
        ParticleSettings.Changed += OnParticlesChanged;
        ReloadImageParticles();
        _clock.Restart();
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ParticleAssets.Changed -= OnParticlesChanged;
        ParticleSettings.Changed -= OnParticlesChanged;
        _timer.Stop();
    }

    private void OnParticlesChanged()
    {
        ReloadImageParticles();
        InvalidateVisual();
    }

    private void ReloadImageParticles()
    {
        foreach (var bitmap in _particleImages) bitmap.Dispose();
        _particleImages.Clear();
        _imageParticles.Clear();

        foreach (var path in ParticleAssets.GetImages())
        {
            try
            {
                using var stream = File.OpenRead(path);
                _particleImages.Add(new Bitmap(stream));
            }
            catch
            {
                // Skip unreadable images.
            }
        }

        if (_particleImages.Count > 0)
        {
            var random = Random.Shared;
            for (var i = 0; i < 18; i++)
            {
                _imageParticles.Add(new ImageParticle
                {
                    NormX = random.NextDouble(),
                    Y = random.NextDouble() * 1.2 - 0.1,
                    Size = 26 + random.NextDouble() * 30,
                    SpeedY = 0.03 + random.NextDouble() * 0.06,
                    Rotation = random.NextDouble() * Math.PI * 2,
                    RotSpeed = (random.NextDouble() - 0.5) * 1.6,
                    ImageIndex = random.Next(_particleImages.Count),
                    WobblePhase = random.NextDouble() * Math.PI * 2,
                    WobbleSpeed = 0.4 + random.NextDouble() * 0.8
                });
            }
        }

        _lastImageTime = _clock.Elapsed.TotalSeconds;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (VisualRoot != null && IsVisible && Bounds.Width > 0 && Bounds.Height > 0)
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0) return;

        var time = _clock.Elapsed.TotalSeconds;

        if (ParticleSettings.Mode == ParticleSettings.Images && _particleImages.Count > 0)
        {
            RenderImageParticles(context, width, height, time);
            return;
        }

        using (context.PushClip(new Rect(Bounds.Size)))
        {
            var span1 = 1.0 + 0.10 * Math.Sin(time * 0.4);
            var span2 = 1.0 + 0.12 * Math.Cos(time * 0.35 + 1.0);

            var nebula1 = new Point(width * 0.86 + Math.Sin(time * 0.15) * 22, 70 + Math.Cos(time * 0.18) * 16);
            var nebula2 = new Point(60 + Math.Cos(time * 0.14) * 18, height * 0.78 + Math.Sin(time * 0.17) * 24);

            var positions = new Point[_souls.Count];
            var alphas = new double[_souls.Count];

            for (var i = 0; i < _souls.Count; i++)
            {
                var soul = _souls[i];
                var pulse = Math.Sin(time * soul.PulseSpeed + soul.PulsePhase);

                var x = soul.NormX * width
                        + Math.Sin(time * soul.SpeedX + soul.PhaseX) * 26.0
                        + Math.Cos(time * (soul.SpeedX * 0.43) + soul.PhaseY) * 10.0;

                var y = soul.NormY * height
                        + Math.Cos(time * soul.SpeedY + soul.PhaseY) * 24.0
                        + Math.Sin(time * (soul.SpeedY * 0.47) + soul.PhaseX) * 9.0;

                positions[i] = new Point(x, y);
                alphas[i] = Math.Clamp(soul.Brightness * (0.78 + 0.22 * pulse), 0.0, 1.0);
            }

            DrawGlow(context, nebula1, 560 * span1, 0.075);
            DrawGlow(context, nebula1, 300 * span1, 0.10);
            DrawGlow(context, nebula2, 480 * span2, 0.055);
            DrawGlow(context, nebula2, 250 * span2, 0.085);

            const double maxConnectionDist = 150.0;
            for (var i = 0; i < _souls.Count; i++)
            {
                for (var j = i + 1; j < _souls.Count; j++)
                {
                    var p1 = positions[i];
                    var p2 = positions[j];
                    var dx = p1.X - p2.X;
                    var dy = p1.Y - p2.Y;
                    var dist = Math.Sqrt(dx * dx + dy * dy);

                    if (dist < maxConnectionDist)
                    {
                        var lineAlpha = (1.0 - dist / maxConnectionDist) * 30.0;
                        if (lineAlpha > 3)
                        {
                            var lineBrush = new SolidColorBrush(Color.FromArgb((byte)lineAlpha, _lineColor.R, _lineColor.G, _lineColor.B));
                            context.DrawLine(new Pen(lineBrush, 1.0), p1, p2);
                        }
                    }
                }
            }

            for (var i = 0; i < _souls.Count; i++)
            {
                var soul = _souls[i];
                var center = positions[i];
                var alpha = alphas[i];
                var breathe = 1.0 + 0.06 * Math.Sin(time * soul.PulseSpeed * 0.8 + soul.PulsePhase);

                DrawGlow(context, center, soul.Size * 7.2 * breathe, 0.06 * alpha);
                DrawGlow(context, center, soul.Size * 3.4 * breathe, 0.16 * alpha);
                DrawGlow(context, center, soul.Size * 1.9 * breathe, 0.38 * alpha);
                DrawGlow(context, center, soul.Size * breathe, 0.95 * alpha);
                DrawGlow(context, center, soul.Size * 0.55, alpha);
            }
        }
    }

    private void RenderImageParticles(DrawingContext context, double width, double height, double time)
    {
        var delta = Math.Clamp(time - _lastImageTime, 0, 0.1);
        _lastImageTime = time;

        using (context.PushClip(new Rect(Bounds.Size)))
        {
            foreach (var particle in _imageParticles)
            {
                particle.Y += particle.SpeedY * delta;
                particle.Rotation += particle.RotSpeed * delta;

                if (particle.Y > 1.15)
                {
                    particle.Y = -0.15;
                    particle.NormX = Random.Shared.NextDouble();
                    particle.ImageIndex = Random.Shared.Next(_particleImages.Count);
                }

                var x = particle.NormX * width + Math.Sin(time * particle.WobbleSpeed + particle.WobblePhase) * 18;
                var y = particle.Y * height;
                var image = _particleImages[particle.ImageIndex % _particleImages.Count];
                var size = particle.Size;

                using (context.PushOpacity(0.9))
                using (context.PushTransform(Matrix.CreateRotation(particle.Rotation) * Matrix.CreateTranslation(x, y)))
                {
                    context.DrawImage(
                        image,
                        new Rect(0, 0, image.PixelSize.Width, image.PixelSize.Height),
                        new Rect(-size / 2, -size / 2, size, size));
                }
            }
        }
    }

    private void DrawGlow(DrawingContext context, Point center, double size, double opacity)
    {
        if (size <= 0 || opacity <= 0.002 || _nebulaBrush == null) return;

        var rect = new Rect(center.X - size * 0.5, center.Y - size * 0.5, size, size);

        using (context.PushOpacity(Math.Clamp(opacity, 0.0, 1.0)))
        {
            var radiusX = size * 0.5;
            var radiusY = size * 0.5;
            context.DrawEllipse(_nebulaBrush, null, center, radiusX, radiusY);
        }
    }
}
