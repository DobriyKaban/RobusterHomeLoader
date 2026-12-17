using System.Text.Json;
using Robuster.App.ViewModels;
using Robuster.Core.Storage;
using Robuster.Extensibility;
using Serilog;

namespace Robuster.App.Services;

public sealed class LauncherShell : ILauncherShell
{
    private readonly ConfigRepository _config;
    private readonly ILogger _logger = Log.ForContext<LauncherShell>();
    private MainWindowViewModel? _main;
    private NavPanelPosition _position;

    public LauncherShell(ConfigRepository config)
    {
        _config = config;
        _position = LoadPosition();
        TabOrder = LoadOrder();
    }

    public NavPanelPosition Position
    {
        get => _position;
        set
        {
            if (_position == value) return;
            _position = value;
            _ = _config.SetValueAsync("nav.position", value.ToString());
            _logger.Information("Nav panel position changed to {Position}", value);
            _main?.OnShellPositionChanged(value);
            LayoutChanged?.Invoke();
        }
    }

    public IReadOnlyList<string> TabOrder { get; private set; }

    public void MoveTab(string tabId, int newIndex)
    {
        _main?.MoveNavigationTab(tabId, newIndex);
        LayoutChanged?.Invoke();
    }

    public event Action? LayoutChanged;

    internal void Attach(MainWindowViewModel main) => _main = main;

    internal void SaveOrder(IReadOnlyList<string> ids)
    {
        TabOrder = ids;
        _ = _config.SetValueAsync("nav.order", JsonSerializer.Serialize(ids));
    }

    internal void PublishLayout(MainWindowViewModel main)
    {
        _main = main;
        main.EventBus?.Publish(new NavLayoutChangedEvent(_position, TabOrder));
    }

    private NavPanelPosition LoadPosition()
    {
        try
        {
            var raw = _config.GetValueAsync("nav.position", nameof(NavPanelPosition.Left)).GetAwaiter().GetResult();
            return Enum.TryParse<NavPanelPosition>(raw, true, out var parsed) ? parsed : NavPanelPosition.Left;
        }
        catch
        {
            return NavPanelPosition.Left;
        }
    }

    private IReadOnlyList<string> LoadOrder()
    {
        try
        {
            var raw = _config.GetValueAsync("nav.order", (string?)null).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(raw)) return [];
            var ids = JsonSerializer.Deserialize<List<string>>(raw);
            return ids ?? [];
        }
        catch
        {
            return [];
        }
    }
}
