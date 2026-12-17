using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Styling;

namespace Robuster.App.Controls;

public sealed class PageFadeTransition : IPageTransition
{
    public TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(240);

    public Task Start(Visual? from, Visual? to, bool forwardDirection, CancellationToken cancellationToken)
    {
        var tasks = new List<Task>();
        var direction = forwardDirection ? 1.0 : -1.0;

        if (from != null && !ReferenceEquals(from, to))
            tasks.Add(Exit(from, -direction * 7.0, cancellationToken));
        if (to != null && !ReferenceEquals(from, to))
            tasks.Add(Enter(to, direction * 14.0, Duration, cancellationToken));

        return tasks.Count == 0 ? Task.CompletedTask : AwaitAndRestore(tasks, from, to, cancellationToken);
    }

    private static async Task AwaitAndRestore(List<Task> tasks, Visual? from, Visual? to, CancellationToken cancellationToken)
    {
        try
        {
            await Task.WhenAll(tasks);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                if (to != null)
                {
                    to.RenderTransform = null;
                    to.Opacity = 1;
                }
                if (from != null)
                {
                    from.RenderTransform = null;
                    from.Opacity = 1;
                }
            }
        }
    }

    private static async Task Exit(Visual target, double offsetY, CancellationToken cancellationToken)
    {
        var transform = new TranslateTransform(0, 0);
        target.RenderTransform = transform;

        var slide = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(120),
            Easing = new CubicEaseIn(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.YProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.YProperty, offsetY) } }
            }
        };

        var fade = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(120),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 0d) } }
            }
        };

        await Task.WhenAll(slide.RunAsync(transform, cancellationToken), fade.RunAsync(target, cancellationToken));
    }

    private static async Task Enter(Visual target, double offsetY, TimeSpan duration, CancellationToken cancellationToken)
    {
        target.Opacity = 0;
        var transform = new TranslateTransform(0, offsetY);
        target.RenderTransform = transform;

        var slide = new Animation
        {
            Duration = duration,
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.YProperty, offsetY) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.YProperty, 0d) } }
            }
        };

        var fade = new Animation
        {
            Duration = duration,
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } }
            }
        };

        await Task.WhenAll(slide.RunAsync(transform, cancellationToken), fade.RunAsync(target, cancellationToken));
    }
}
