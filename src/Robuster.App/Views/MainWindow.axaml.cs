using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Robuster.App.ViewModels;
using Robuster.Extensibility;

namespace Robuster.App.Views;

public partial class MainWindow : Window
{
    private static readonly Thickness MaximizedPad = new(8);
    private const string NavTabFormat = "robuster-nav-tab";
    private NavigationItemViewModel? _navDragItem;
    private Point _navDragOrigin;
    private bool _navDragActive;
    private int _lastSelectedIndex;

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Classes.Set("compact", ClientSize.Width < 1140 || ClientSize.Height < 720);
        Loaded += (_, _) => ApplyNavLayout(((MainWindowViewModel?)DataContext)?.NavPosition ?? NavPanelPosition.Left);
        KeyDown += OnMainWindowKeyDown;
        AddHandler(PointerMovedEvent, MaybeStartNavDrag, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        AddHandler(PointerReleasedEvent, EndNavDragTracking, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        AddHandler(DragDrop.DragOverEvent, NavDragOver);
        AddHandler(DragDrop.DropEvent, NavDrop);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainWindowViewModel vm) return;
        vm.PropertyChanged -= OnMainPropertyChanged;
        vm.PropertyChanged += OnMainPropertyChanged;
        ApplyNavLayout(vm.NavPosition);
        UpdateNavIndicator(vm);
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (e.PropertyName == nameof(MainWindowViewModel.NavPosition))
            ApplyNavLayout(vm.NavPosition);
        if (e.PropertyName == nameof(MainWindowViewModel.SelectedNavigationItem))
            UpdateNavIndicator(vm);
    }

    private void UpdateNavIndicator(MainWindowViewModel vm)
    {
        if (NavIndicator == null) return;
        var index = vm.SelectedNavigationItem == null ? 0 : vm.NavigationItems.IndexOf(vm.SelectedNavigationItem);
        if (index < 0) index = 0;

        if (PageHost != null)
            PageHost.IsTransitionReversed = index < _lastSelectedIndex;
        _lastSelectedIndex = index;

        var offsetY = index * 38.0;
        NavIndicator.RenderTransform = TransformOperations.Parse(
            $"translateY({offsetY.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
    }

    private void OnMainWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;

        var targetId = e.Key switch
        {
            Key.D1 or Key.NumPad1 => "home",
            Key.D2 or Key.NumPad2 => "servers",
            Key.D3 or Key.NumPad3 => "direct",
            Key.D4 or Key.NumPad4 => "mods",
            Key.D5 or Key.NumPad5 => "accounts",
            Key.D6 or Key.NumPad6 => "tools",
            Key.D7 or Key.NumPad7 => "console",
            Key.D8 or Key.NumPad8 => "settings",
            _ => null
        };

        if (targetId != null)
        {
            var nav = vm.NavigationItems.FirstOrDefault(item => item.Id == targetId);
            if (nav != null)
            {
                vm.SelectNavigationItem(nav);
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.K)
        {
            var servers = vm.NavigationItems.FirstOrDefault(item => item.Id == "servers");
            if (servers != null)
            {
                vm.SelectNavigationItem(servers);
                Dispatcher.UIThread.Post(() =>
                    this.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Name == "ServerSearch")?.Focus());
                e.Handled = true;
            }
        }
    }

    private void ApplyNavLayout(NavPanelPosition position)
    {
        if (NavPanel == null || ContentDock == null) return;

        DockPanel.SetDock(NavPanel, position switch
        {
            NavPanelPosition.Top => Dock.Top,
            NavPanelPosition.Left => Dock.Left,
            NavPanelPosition.Right => Dock.Right,
            _ => Dock.Bottom
        });

        var vertical = position is NavPanelPosition.Left or NavPanelPosition.Right;
        NavPanel.Width = vertical ? 224 : double.NaN;
        NavPanel.MaxWidth = vertical ? 224 : 960;
        NavPanel.Margin = vertical ? default : new Thickness(18, 4, 18, 6);
        NavPanel.CornerRadius = vertical ? default : new CornerRadius(10);
        NavPanel.BorderThickness = position switch
        {
            NavPanelPosition.Left => new Thickness(0, 0, 1, 0),
            NavPanelPosition.Right => new Thickness(1, 0, 0, 0),
            _ => new Thickness(1)
        };

        if (SidebarGrid != null)
            SidebarGrid.Margin = vertical ? new Thickness(11, 12, 11, 9) : new Thickness(6, 4);

        if (SidebarHeader != null) SidebarHeader.IsVisible = vertical;
        if (SidebarStationCard != null) SidebarStationCard.IsVisible = vertical;
        if (SidebarNavLabel != null) SidebarNavLabel.IsVisible = vertical;
        if (SidebarStatusCard != null) SidebarStatusCard.IsVisible = vertical;
        if (SidebarAccountCard != null) SidebarAccountCard.IsVisible = vertical;
        if (SidebarFooter != null) SidebarFooter.IsVisible = vertical;
        if (NavIndicator != null) NavIndicator.IsVisible = vertical;

        var panel = NavItems?.GetVisualDescendants().OfType<UniformGrid>().FirstOrDefault();
        if (panel == null) return;
        panel.Rows = vertical ? 0 : 1;
        panel.Columns = vertical ? 1 : 0;
    }

    private void NavItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Button { DataContext: NavigationItemViewModel item }) return;
        _navDragItem = item;
        _navDragOrigin = e.GetPosition(this);
        _navDragActive = false;
    }

    private void MaybeStartNavDrag(object? sender, PointerEventArgs e)
    {
        if (_navDragItem == null || _navDragActive) return;
        var delta = e.GetPosition(this) - _navDragOrigin;
        if (Math.Abs(delta.X) < 8 && Math.Abs(delta.Y) < 8) return;

        _navDragActive = true;
        var item = _navDragItem;
        var data = new DataObject();
        data.Set(NavTabFormat, item);
        _ = DragDrop.DoDragDrop(e, data, DragDropEffects.Move);
    }

    private void EndNavDragTracking(object? sender, PointerEventArgs e)
    {
        _navDragItem = null;
        _navDragActive = false;
    }

    private void NavDragOver(object? sender, DragEventArgs e)
    {
        if (e.Data.Get(NavTabFormat) is not NavigationItemViewModel dragged) return;
        var target = FindNavDataContext(e.Source as Visual);
        if (target == null || ReferenceEquals(target, dragged)) return;
        if (DataContext is MainWindowViewModel vm)
        {
            var index = vm.NavigationItems.IndexOf(target);
            if (index >= 0) vm.MoveNavigationTab(dragged.Id, index);
        }

        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void NavDrop(object? sender, DragEventArgs e)
    {
        if (e.Data.Get(NavTabFormat) == null) return;
        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    private static NavigationItemViewModel? FindNavDataContext(Visual? source)
    {
        while (source != null)
        {
            if (source is Button { DataContext: NavigationItemViewModel nav }) return nav;
            source = source.GetVisualParent();
        }
        return null;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (DataContext is MainWindowViewModel vm) vm.ShutdownAddonsAsync().GetAwaiter().GetResult();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty)
        {
            var maximized = WindowState == WindowState.Maximized;
            if (RootLayout is not null) RootLayout.Margin = maximized ? MaximizedPad : default;
            if (MaxIcon is not null) MaxIcon.Kind = maximized ? "restore" : "max";
        }
    }

    private void TitleZone_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsWithinInteractive(e.Source as Visual)) return;

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && WindowState is not WindowState.Maximized)
        {
            BeginMoveDrag(e);
        }
    }

    private void TitleZone_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsWithinInteractive(e.Source as Visual)) return;

        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    public Task<ImageEditResult?> OpenImageEditorAsync(string imagePath)
    {
        var completion = new TaskCompletionSource<ImageEditResult?>();
        ImageEditor.Open(imagePath, result => completion.TrySetResult(result));
        return completion.Task;
    }

    private void Maximize_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private bool IsWithinInteractive(Visual? source)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, TitleZone))
        {
            if (current is Avalonia.Controls.Button
                or Avalonia.Controls.Primitives.ToggleButton
                or Avalonia.Controls.Primitives.Thumb
                or Avalonia.Controls.TextBox
                or Avalonia.Controls.ComboBox
                or Avalonia.Controls.Slider)
            {
                return true;
            }

            current = ((StyledElement)current).Parent as Visual;
        }

        return false;
    }
}
