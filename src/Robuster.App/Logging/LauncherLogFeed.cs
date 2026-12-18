using Serilog.Core;
using Serilog.Events;

namespace Robuster.App.Logging;

public sealed record LauncherLogEntry(DateTimeOffset Timestamp, LogEventLevel Level, string Source, string Message)
{
    public string TimeLabel => Timestamp.LocalDateTime.ToString("HH:mm:ss");
    public string StreamLabel => Level switch
    {
        LogEventLevel.Error or LogEventLevel.Fatal => "error",
        LogEventLevel.Warning => "warn",
        LogEventLevel.Debug or LogEventLevel.Verbose => "debug",
        _ => "info"
    };
    public bool IsError => Level is LogEventLevel.Error or LogEventLevel.Fatal or LogEventLevel.Warning;
    public bool IsWarning => Level == LogEventLevel.Warning;
    public bool IsSevere => Level is LogEventLevel.Error or LogEventLevel.Fatal;
    public bool IsDebug => Level is LogEventLevel.Debug or LogEventLevel.Verbose;
}

public sealed class LauncherLogFeed : ILogEventSink
{
    private const int MaxEntries = 500;
    private static readonly object Sync = new();
    private static readonly List<LauncherLogEntry> Buffer = [];

    public static LauncherLogFeed Instance { get; } = new();

    public static event Action<LauncherLogEntry>? EntryAdded;
    public static event Action? Cleared;

    public static IReadOnlyList<LauncherLogEntry> Snapshot()
    {
        lock (Sync)
        {
            return [.. Buffer];
        }
    }

    public static void Clear()
    {
        lock (Sync)
        {
            Buffer.Clear();
        }
        Cleared?.Invoke();
    }

    public void Emit(LogEvent logEvent)
    {
        var source = "launcher";
        if (logEvent.Properties.TryGetValue("SourceContext", out var ctx) &&
            ctx is ScalarValue { Value: string raw } && !string.IsNullOrEmpty(raw))
        {
            var dot = raw.LastIndexOf('.');
            source = dot >= 0 && dot + 1 < raw.Length ? raw[(dot + 1)..] : raw;
        }

        var message = logEvent.RenderMessage();
        if (logEvent.Exception != null)
            message = $"{message} — {logEvent.Exception.GetType().Name}: {logEvent.Exception.Message}";

        var entry = new LauncherLogEntry(logEvent.Timestamp, logEvent.Level, source, message);
        AppendEntry(entry);
    }

    public static void Append(LogEventLevel level, string source, string message) =>
        AppendEntry(new LauncherLogEntry(DateTimeOffset.Now, level, source, message));

    private static void AppendEntry(LauncherLogEntry entry)
    {
        lock (Sync)
        {
            Buffer.Add(entry);
            if (Buffer.Count > MaxEntries)
                Buffer.RemoveAt(0);
        }
        EntryAdded?.Invoke(entry);
    }
}

