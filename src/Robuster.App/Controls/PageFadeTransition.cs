using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Robuster.App.Controls;

public sealed class PageFadeTransition : IPageTransition
{
    public TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(220);

    public Task Start(Visual? from, Visual? to, bool forwardDirection, CancellationToken cancellationToken)
    {
        var tasks = new List<Task>();
        if (from != null)
            tasks.Add(Run(from, 1, 0, 1.0, 0.99));
        if (to != null)
            tasks.Add(Run(to, 0, 1, 0.985, 1.0));
        return Task.WhenAll(tasks);
    }

    private static Task Run(Visual target, double fromOpacity, double toOpacity, double fromScale, double toScale)
    {
        target.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, fromOpacity),
                        new Setter(ScaleTransform.ScaleXProperty, fromScale),
                        new Setter(ScaleTransform.ScaleYProperty, fromScale)
                    }
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, toOpacity),
                        new Setter(ScaleTransform.ScaleXProperty, toScale),
                        new Setter(ScaleTransform.ScaleYProperty, toScale)
                    }
                }
            }
        };
        return animation.RunAsync(target);
    }
}
