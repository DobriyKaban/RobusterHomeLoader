using System.Reflection;
using HarmonyLib;

namespace Robuster.Modding;

public interface IRobusterLogger
{
    void Trace(string message, params object?[] args) { }
    void Debug(string message, params object?[] args);
    void Information(string message, params object?[] args);
    void Warning(string message, params object?[] args);
    void Warning(Exception ex, string message, params object?[] args);
    void Error(string message, params object?[] args);
    void Error(Exception ex, string message, params object?[] args);
}

public static class RobusterLogSettings
{
    private static volatile bool _enableLoaderLogs = true;
    private static volatile bool _enableDebug;
    private static volatile bool _enableTrace;

    public static bool EnableLoaderLogs
    {
        get => _enableLoaderLogs;
        set => _enableLoaderLogs = value;
    }

    public static bool EnableDebug
    {
        get => _enableDebug;
        set => _enableDebug = value;
    }

    public static bool EnableTrace
    {
        get => _enableTrace;
        set => _enableTrace = value;
    }

    public static void Configure(bool enableLoaderLogs, bool enableDebug, bool enableTrace)
    {
        _enableLoaderLogs = enableLoaderLogs;
        _enableDebug = enableDebug;
        _enableTrace = enableTrace;
    }
}

public sealed class ConsoleRobusterLogger : IRobusterLogger
{
    private readonly string _prefix;
    public ConsoleRobusterLogger(string prefix = "ROBUSTER") => _prefix = prefix;

    public void Trace(string message, params object?[] args)
    {
        if (RobusterLogSettings.EnableTrace)
            Write("TRACE", message, args);
    }

    public void Debug(string message, params object?[] args)
    {
        if (RobusterLogSettings.EnableLoaderLogs && RobusterLogSettings.EnableDebug)
            Write("DEBUG", message, args);
    }

    public void Information(string message, params object?[] args)
    {
        if (RobusterLogSettings.EnableLoaderLogs)
            Write("INFO", message, args);
    }

    public void Warning(string message, params object?[] args)
    {
        if (RobusterLogSettings.EnableLoaderLogs)
            Write("WARN", message, args);
    }

    public void Warning(Exception ex, string message, params object?[] args)
    {
        if (RobusterLogSettings.EnableLoaderLogs)
            Write("WARN", $"{message}: {ex}", args);
    }

    public void Error(string message, params object?[] args) => Write("ERROR", message, args);
    public void Error(Exception ex, string message, params object?[] args) => Write("ERROR", $"{message}: {ex}", args);

    private void Write(string level, string message, object?[] args)
    {
        try
        {
            var text = FormatMessage(message, args);
            Console.WriteLine($"[ROBUSTER][{level}] [{_prefix}] {text}");
        }
        catch
        {
            Console.WriteLine($"[ROBUSTER][{level}] [{_prefix}] {message}");
        }
    }

    private static string FormatMessage(string message, object?[]? args)
    {
        if (string.IsNullOrEmpty(message) || args == null || args.Length == 0)
            return message;

        var sb = new System.Text.StringBuilder(message.Length + 32);
        var sequentialIndex = 0;

        for (var i = 0; i < message.Length; i++)
        {
            var ch = message[i];
            if (ch == '{')
            {
                if (i + 1 < message.Length && message[i + 1] == '{')
                {
                    sb.Append('{');
                    i++;
                    continue;
                }

                var closeIdx = message.IndexOf('}', i + 1);
                if (closeIdx < 0)
                {
                    sb.Append(message, i, message.Length - i);
                    break;
                }

                var token = message.Substring(i + 1, closeIdx - i - 1);
                var suffixIdx = token.IndexOfAny([',', ':']);
                var keyPart = suffixIdx >= 0 ? token[..suffixIdx] : token;
                var formatSuffix = suffixIdx >= 0 ? token[suffixIdx..] : string.Empty;
                var normalizedKey = keyPart.TrimStart('@', '$');

                var argIndex = int.TryParse(normalizedKey, out var explicitIndex) && explicitIndex >= 0
                    ? explicitIndex
                    : sequentialIndex++;

                if (argIndex >= 0 && argIndex < args.Length)
                {
                    var val = args[argIndex];
                    if (string.IsNullOrEmpty(formatSuffix))
                    {
                        sb.Append(val?.ToString() ?? "null");
                    }
                    else
                    {
                        try
                        {
                            sb.AppendFormat("{0" + formatSuffix + "}", val);
                        }
                        catch
                        {
                            sb.Append(val?.ToString() ?? "null");
                        }
                    }
                }
                else
                {
                    sb.Append('{').Append(token).Append('}');
                }

                i = closeIdx;
                continue;
            }

            if (ch == '}' && i + 1 < message.Length && message[i + 1] == '}')
            {
                sb.Append('}');
                i++;
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString();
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
