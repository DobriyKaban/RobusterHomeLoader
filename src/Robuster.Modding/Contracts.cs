using System.Reflection;
using HarmonyLib;

namespace Robuster.Modding;

public interface IRobusterLogger
{
    void Debug(string message, params object?[] args);
    void Information(string message, params object?[] args);
    void Warning(string message, params object?[] args);
    void Warning(Exception ex, string message, params object?[] args);
    void Error(string message, params object?[] args);
    void Error(Exception ex, string message, params object?[] args);
}

public sealed class ConsoleRobusterLogger : IRobusterLogger
{
    private readonly string _prefix;
    public ConsoleRobusterLogger(string prefix = "ROBUSTER") => _prefix = prefix;

    public void Debug(string message, params object?[] args) => Write("DEBUG", message, args);
    public void Information(string message, params object?[] args) => Write("INFO", message, args);
    public void Warning(string message, params object?[] args) => Write("WARN", message, args);
    public void Warning(Exception ex, string message, params object?[] args) => Write("WARN", $"{message}: {ex}", args);
    public void Error(string message, params object?[] args) => Write("ERROR", message, args);
    public void Error(Exception ex, string message, params object?[] args) => Write("ERROR", $"{message}: {ex}", args);

    private void Write(string level, string message, object?[] args)
    {
        try
        {
            var text = args != null && args.Length > 0 ? string.Format(message, args) : message;
            Console.WriteLine($"[{level}] [{_prefix}] {text}");
        }
        catch
        {
            Console.WriteLine($"[{level}] [{_prefix}] {message}");
        }
    }
}

public static class RobusterLog
{
    public static IRobusterLogger ForContext<T>() => new ConsoleRobusterLogger(typeof(T).Name);
    public static IRobusterLogger ForContext(string category) => new ConsoleRobusterLogger(category);
}

public interface IModContext
{
    Assembly? RobClientAssembly { get; }
    Assembly? RobSharedAssembly { get; }
    Harmony Harmony { get; }
    IRobusterLogger Logger { get; }
}

public interface IRobusterMod
{
    string Id { get; }
    string Name { get; }
    string Version { get; }
    string Description { get; }
    bool IsEnabled { get; set; }
    string? FilePath => null;

    void OnPreload(IModContext context);
    void OnEngineLoaded(IModContext context);
}

public class ModContext(
    Assembly? clientAssembly,
    Assembly? sharedAssembly,
    Harmony harmony,
    IRobusterLogger? logger = null) : IModContext
{
    public Assembly? RobClientAssembly { get; } = clientAssembly;
    public Assembly? RobSharedAssembly { get; } = sharedAssembly;
    public Harmony Harmony { get; } = harmony;
    public IRobusterLogger Logger { get; } = logger ?? RobusterLog.ForContext<ModContext>();
}
