namespace Robuster.Extensibility;

public interface ILauncherPlugin
{
    string Id { get; }
    string Name { get; }
    string Version { get; }
    string Author { get; }
    string Description { get; }

    Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default);
    Task ShutdownAsync(CancellationToken cancellationToken = default);
}

public interface IPluginContext
{
    IServiceProvider Services { get; }
    IEventBus EventBus { get; }
    string PluginDataDirectory { get; }

    void RegisterNavigationTab(PluginNavigationTab tab);
}

public record PluginNavigationTab(
    string Id,
    string Title,
    string IconName,
    Func<object> ViewFactory,
    int Order = 100
);

public interface IEventBus
{
    void Subscribe<T>(Action<T> handler);
    void Publish<T>(T eventData);
}

public record GameStartingEvent(string ServerAddress, string EngineVersion, string? ForkId);
public record GameExitedEvent(int ExitCode);
public record AccountChangedEvent(Guid? UserId, string? Username);
