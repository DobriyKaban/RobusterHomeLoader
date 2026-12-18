using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Robuster.App.Logging;

public static class LauncherRuntimeLogging
{
    public static LoggingLevelSwitch LevelSwitch { get; } = new(LogEventLevel.Information);
    public static ToggleableSink FileSink { get; } = new();

    public static void Configure(bool launcherFileEnabled, bool launcherVerbose)
    {
        FileSink.Enabled = launcherFileEnabled;
        LevelSwitch.MinimumLevel = launcherVerbose ? LogEventLevel.Verbose : LogEventLevel.Debug;
    }

    public static ILogEventSink CreateFileSink(string logFilePattern)
    {
        var inner = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.File(logFilePattern, rollingInterval: RollingInterval.Day, shared: true)
            .CreateLogger();
        FileSink.Attach(inner);
        return FileSink;
    }
}

public sealed class ToggleableSink : ILogEventSink, IDisposable
{
    private volatile bool _enabled = true;
    private ILogger? _inner;

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public void Attach(ILogger inner) => _inner = inner;

    public void Emit(LogEvent logEvent)
    {
        if (!_enabled) return;
        _inner?.Write(logEvent);
    }

    public void Dispose()
    {
        if (_inner is IDisposable disposable)
            disposable.Dispose();
        _inner = null;
    }
}

