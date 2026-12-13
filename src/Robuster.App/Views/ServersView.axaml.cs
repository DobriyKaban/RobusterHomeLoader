using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Robuster.App.Controls;
using Robuster.App.Services;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class ServersView : UserControl
{
    private ServersViewModel? _viewModel;

    public ServersView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = DataContext as ServersViewModel;
        if (_viewModel != null) _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ServersViewModel.SelectedServer) || _viewModel?.SelectedServer == null) return;
        Dispatcher.UIThread.Post(() => AnimateEntrance(DetailsPanel));
    }

    private void ServerRow_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control) return;
        if (!e.GetCurrentPoint(control).Properties.IsRightButtonPressed) return;
        if (control.DataContext is not ServerItemViewModel server) return;
        if (_viewModel == null) return;

        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem
        {
            Header = server.IsFavorite ? "Убрать из избранного" : "Добавить в избранное",
            Icon = new VectorIcon
            {
                Kind = server.IsFavorite ? "star-filled" : "star",
                Width = 13,
                Height = 13,
                Foreground = ThemeBrushes.Resolve("Brass", "#C2A4F1")
            },
            Command = _viewModel.ToggleFavoriteCommand,
            CommandParameter = server
        });
        menu.Open(control);
        e.Handled = true;
    }

    private static void AnimateEntrance(Control target)
    {
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(240),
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
                        new Setter(TranslateTransform.YProperty, 10.0)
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
}
