namespace Robuster.Extensibility;

public interface ILauncherAddon
{
    string Id { get; }
    string Name { get; }
    string Version { get; }
    string Author { get; }
    string Description { get; }

    Task InitializeAsync(IAddonContext context, CancellationToken cancellationToken = default);
    Task ShutdownAsync(CancellationToken cancellationToken = default);
}

public interface IAddonContext
{
    IServiceProvider Services { get; }
    IEventBus EventBus { get; }
    string AddonDataDirectory { get; }
    ILauncherShell Shell { get; }

    void RegisterNavigationTab(AddonNavigationTab tab);
    void DecorateNavigationTab(string tabId, Func<object, object> decorator);
    void RegisterTheme(ThemeContribution theme);
    void RegisterSettingsSection(AddonSettingsSection section);
    void RegisterCommandPaletteEntry(AddonCommand command);
    void RegisterLaunchInterceptor(Func<LaunchRequest, Task<LaunchResult>> interceptor);
    IDisposable RegisterHook<T>(Action<T> handler) where T : class;
}

public enum NavPanelPosition
{
    Top,
    Bottom,
    Left,
    Right
}

public interface ILauncherShell
{
    NavPanelPosition Position { get; set; }
    IReadOnlyList<string> TabOrder { get; }
    void MoveTab(string tabId, int newIndex);
    event Action? LayoutChanged;
}

public interface IAddonStateStore
{
    IReadOnlyCollection<string> LoadDisabled();
    void SaveDisabled(IEnumerable<string> ids);
}

public sealed record AddonState(
    string Id,
    string Name,
    string Version,
    string Author,
    string Description,
    bool IsEnabled,
    bool IsInitialized,
    string? LoadError,
    string DllPath,
    int TabCount,
    int ThemeCount,
    int SectionCount,
    int CommandCount,
    int InterceptorCount,
    bool DecoratesPages);

public sealed class LaunchRequest
{
    public required string ServerAddress { get; init; }
    public required string EngineVersion { get; init; }
    public string? ForkId { get; init; }
    public Dictionary<string, string?> Environment { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record LaunchResult(bool Proceed = true, string? CancelReason = null)
{
    public static readonly LaunchResult Continue = new();
    public static LaunchResult Cancel(string reason) => new(false, reason);
}

public record AddonNavigationTab(
    string Id,
    string Title,
    string IconName,
    Func<object> ViewFactory,
    int Order = 100
);

public record ThemeContribution(
    string Id,
    string Name,
    string AccentHex,
    string BackgroundHex,
    string SoulTintHex,
    double SoulOpacity = 1.0
);

public record AddonSettingsSection(
    string Id,
    string Title,
    Func<object> ViewFactory,
    int Order = 100
);

public record AddonCommand(
    string Id,
    string Title,
    string Description,
    Func<Task> Execute
);

public interface IEventBus
{
    void Subscribe<T>(Action<T> handler);
    IDisposable SubscribeScoped<T>(Action<T> handler);
    void Publish<T>(T eventData);
}

public record GameStartingEvent(string ServerAddress, string EngineVersion, string? ForkId);
public record GameExitedEvent(int ExitCode);
public record AccountChangedEvent(Guid? UserId, string? Username);
public record ThemeChangedEvent(string? ThemeId);
public record AddonLoadedEvent(string AddonId, string AddonName);
public record NavLayoutChangedEvent(NavPanelPosition Position, IReadOnlyList<string> TabOrder);
