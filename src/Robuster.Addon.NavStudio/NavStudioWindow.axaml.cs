using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Robuster.Extensibility;

namespace Robuster.Addon.NavStudio;

public partial class NavStudioWindow : Window
{
    private readonly ILauncherShell _shell;
    private readonly ObservableCollection<NavTabItem> _tabs = [];

    public NavStudioWindow(ILauncherShell shell, IReadOnlyList<(string Id, string Title)>? tabs = null)
    {
        InitializeComponent();
        _shell = shell;
        _shell.LayoutChanged += OnLayoutChanged;

        foreach (var (id, title) in tabs ?? []) _tabs.Add(new NavTabItem(id, title));
        RebuildTabList();
        SyncPositionButtons(_shell.Position);
        BindPositionButton(PosTop, NavPanelPosition.Top);
        BindPositionButton(PosBottom, NavPanelPosition.Bottom);
        BindPositionButton(PosLeft, NavPanelPosition.Left);
        BindPositionButton(PosRight, NavPanelPosition.Right);
        CloseBtn.Click += (_, _) => Close();
        Closing += (_, _) => _shell.LayoutChanged -= OnLayoutChanged;
    }

    private void BindPositionButton(ToggleButton button, NavPanelPosition position)
    {
        button.IsChecked = _shell.Position == position;
        button.Click += (_, _) =>
        {
            _shell.Position = position;
            SyncPositionButtons(position);
        };
    }

    private void SyncPositionButtons(NavPanelPosition position)
    {
        PosTop.IsChecked = position == NavPanelPosition.Top;
        PosBottom.IsChecked = position == NavPanelPosition.Bottom;
        PosLeft.IsChecked = position == NavPanelPosition.Left;
        PosRight.IsChecked = position == NavPanelPosition.Right;
    }

    private void OnLayoutChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess()) return;
        SyncPositionButtons(_shell.Position);
        var order = _shell.TabOrder;
        var reordered = _tabs.OrderBy(tab => IndexOf(order, tab.Id)).ToList();
        if (reordered.SequenceEqual(_tabs)) return;
        _tabs.Clear();
        foreach (var tab in reordered) _tabs.Add(tab);
        RebuildTabList();
    }

    private void RebuildTabList()
    {
        TabList.Children.Clear();
        foreach (var tab in _tabs)
        {
            var row = new Border { Classes = { "tabRow" } };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };

            var label = new TextBlock
            {
                Text = tab.Title,
                FontSize = 12,
                Foreground = ResolveBrush("TextPrimary") ?? Brushes.White,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            Grid.SetColumn(label, 0);

            var up = new Button { Classes = { "arrowBtn" }, Content = "↑" };
            up.Click += (_, _) => Move(tab, -1);
            Grid.SetColumn(up, 1);

            var down = new Button { Classes = { "arrowBtn" }, Content = "↓" };
            down.Click += (_, _) => Move(tab, +1);
            Grid.SetColumn(down, 2);
            down.Margin = new Avalonia.Thickness(4, 0, 0, 0);

            grid.Children.Add(label);
            grid.Children.Add(up);
            grid.Children.Add(down);
            row.Child = grid;
            TabList.Children.Add(row);
        }
    }

    private void Move(NavTabItem tab, int direction)
    {
        var index = _tabs.IndexOf(tab);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= _tabs.Count) return;
        _tabs.Move(index, target);
        _shell.MoveTab(tab.Id, target);
        RebuildTabList();
    }

    private IBrush? ResolveBrush(string key) =>
        this.TryFindResource(key, out var resource) && resource is IBrush brush ? brush : null;

    private static int IndexOf(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase)) return i;
        return int.MaxValue;
    }

    private sealed record NavTabItem(string Id, string Title);
}
