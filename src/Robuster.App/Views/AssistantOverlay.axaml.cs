using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Robuster.App.Models;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class AssistantOverlay : UserControl
{
    private AssistantViewModel? _viewModel;

    public AssistantOverlay()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        InputBox.AddHandler(KeyDownEvent, InputBox_KeyDown, RoutingStrategies.Tunnel);
        SizeChanged += (_, _) => UpdateCompactLayout();
        UpdateCompactLayout();
    }

    private void UpdateCompactLayout()
    {
        var compact = Bounds.Width < 1140 || Bounds.Height < 720;
        AssistantPanel.Classes.Set("compact", compact);
        AssistantFab.Classes.Set("compact", compact);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.Messages.CollectionChanged -= OnMessagesChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as AssistantViewModel;

        if (_viewModel != null)
        {
            _viewModel.Messages.CollectionChanged += OnMessagesChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add &&
            e.NewItems?.OfType<AssistantMessage>().LastOrDefault() is { IsUser: false })
        {
            ScrollToLastMessageStart();
            return;
        }

        ScrollToEnd();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AssistantViewModel.IsTyping) && _viewModel?.IsTyping == true)
            ScrollToEnd();

        if (e.PropertyName == nameof(AssistantViewModel.IsOpen) && _viewModel?.IsOpen == true)
        {
            ScrollToEnd();
            Dispatcher.UIThread.Post(() => InputBox.Focus(), DispatcherPriority.Input);
        }
    }

    private void ScrollToEnd() =>
        Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd(), DispatcherPriority.Background);

    private void ScrollToLastMessageStart() => Dispatcher.UIThread.Post(() =>
    {
        var count = MessagesList.ItemCount;
        if (count == 0 || MessagesList.ContainerFromIndex(count - 1) is not Control container)
        {
            MessagesScroll.ScrollToEnd();
            return;
        }

        var point = container.TranslatePoint(default, MessagesScroll);
        if (point == null)
        {
            MessagesScroll.ScrollToEnd();
            return;
        }

        var target = MessagesScroll.Offset.Y + point.Value.Y - 8;
        var max = Math.Max(0, MessagesScroll.Extent.Height - MessagesScroll.Viewport.Height);
        MessagesScroll.Offset = new Vector(0, Math.Clamp(target, 0, max));
    }, DispatcherPriority.Background);

    private void InputBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;

        e.Handled = true;
        if (_viewModel is { IsTyping: false })
            _viewModel.AskCommand.Execute(null);
    }
}