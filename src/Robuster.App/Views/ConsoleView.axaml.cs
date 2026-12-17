using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class ConsoleView : UserControl
{
    private ConsoleViewModel? _boundVm;

    public ConsoleView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => ScrollToBottom();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundVm != null) _boundVm.VisibleLogs.CollectionChanged -= OnLogsChanged;
        _boundVm = DataContext as ConsoleViewModel;
        if (_boundVm != null) _boundVm.VisibleLogs.CollectionChanged += OnLogsChanged;
    }

    private void OnLogsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!IsEffectivelyVisible) return;
        var nearBottom = LogScrollViewer.Offset.Y >= LogScrollViewer.Extent.Height - LogScrollViewer.Viewport.Height - 48;
        if (e.Action == NotifyCollectionChangedAction.Reset || nearBottom)
            ScrollToBottom();
    }

    private void ScrollToBottom()
    {
        Dispatcher.UIThread.Post(() => LogScrollViewer.ScrollToEnd(), DispatcherPriority.Background);
    }
}

