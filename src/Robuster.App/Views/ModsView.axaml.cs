using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class ModsView : UserControl
{
    private static readonly TimeSpan HooksAnimationDuration = TimeSpan.FromMilliseconds(200);

    private ModsViewModel? _viewModel;
    private double _hooksExpandedHeight;
    private bool _hooksAnimating;

    public ModsView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = DataContext as ModsViewModel;
        if (_viewModel != null) _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ModsViewModel.IsHooksExpanded)) return;
        if (_hooksAnimating || HooksPanel.Bounds.Height <= 0)
        {
            HooksPanel.IsVisible = _viewModel?.IsHooksExpanded ?? true;
            HooksPanel.MaxHeight = double.PositiveInfinity;
            HooksPanel.Opacity = 1;
            return;
        }
        RunHooksAnimation(_viewModel!.IsHooksExpanded);
    }

    private void RunHooksAnimation(bool expanding)
    {
        var panel = HooksPanel;
        _hooksAnimating = true;

        if (expanding)
        {
            panel.IsVisible = true;
            panel.MaxHeight = 0;
            RunHooksKeyframes(0, _hooksExpandedHeight, 0, 1, () =>
            {
                panel.MaxHeight = double.PositiveInfinity;
                _hooksAnimating = false;
            });
        }
        else
        {
            _hooksExpandedHeight = panel.Bounds.Height;
            RunHooksKeyframes(_hooksExpandedHeight, 0, 1, 0, () =>
            {
                panel.IsVisible = false;
                panel.MaxHeight = double.PositiveInfinity;
                panel.Opacity = 1;
                _hooksAnimating = false;
            });
        }
    }

    private void RunHooksKeyframes(double fromHeight, double toHeight, double fromOpacity, double toOpacity, Action onComplete)
    {
        var animation = new Animation
        {
            Duration = HooksAnimationDuration,
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters =
                    {
                        new Setter(MaxHeightProperty, fromHeight),
                        new Setter(Visual.OpacityProperty, fromOpacity)
                    }
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters =
                    {
                        new Setter(MaxHeightProperty, toHeight),
                        new Setter(Visual.OpacityProperty, toOpacity)
                    }
                }
            }
        };

        _ = AnimateAsync();

        async Task AnimateAsync()
        {
            try
            {
                await animation.RunAsync(HooksPanel);
            }
            finally
            {
                onComplete();
            }
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.Data.Contains(DataFormats.Files))
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (e.Data.Contains(DataFormats.Files) && DataContext is ModsViewModel vm)
        {
            var files = e.Data.GetFiles();
            if (files != null)
            {
                var paths = files.Select(f => f.Path.LocalPath).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                if (paths.Length > 0)
                {
                    vm.InstallDroppedFiles(paths);
                    e.Handled = true;
                }
            }
        }
    }
}
