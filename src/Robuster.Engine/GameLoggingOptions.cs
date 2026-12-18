using Robuster.Core.Storage;

namespace Robuster.Engine;

public sealed record GameLoggingOptions(
    bool LogClient,
    bool SeparateModLogger,
    bool LogLoader,
    bool LogLoaderDebug,
    bool LogLoaderTrace,
    bool LogLauncherFile,
    bool LogLauncherVerbose)
{
    public const string KeyLogClient = "logging.client";
    public const string KeySeparateModLogger = "logging.separate";
    public const string KeyLogLoader = "logging.loader";
    public const string KeyLogLoaderDebug = "logging.loader_debug";
    public const string KeyLogLoaderTrace = "logging.loader_trace";
    public const string KeyLogLauncherFile = "logging.launcher_file";
    public const string KeyLogLauncherVerbose = "logging.launcher_verbose";

    public static GameLoggingOptions Default => new(
        LogClient: false,
        SeparateModLogger: false,
        LogLoader: false,
        LogLoaderDebug: false,
        LogLoaderTrace: false,
        LogLauncherFile: true,
        LogLauncherVerbose: false);

    public bool HasAnyClientOrLoaderLogging =>
        LogClient || SeparateModLogger || LogLoader || LogLoaderDebug || LogLoaderTrace;

    public static async Task<GameLoggingOptions> LoadAsync(ConfigRepository config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var logClient = await config.GetValueAsync(KeyLogClient, false);
        var separate = await config.GetValueAsync(KeySeparateModLogger, false);
        var logLoader = await config.GetValueAsync(KeyLogLoader, false);
        var logDebug = await config.GetValueAsync(KeyLogLoaderDebug, false);
        var logTrace = await config.GetValueAsync(KeyLogLoaderTrace, false);
        var launcherFile = await config.GetValueAsync(KeyLogLauncherFile, true);
        var launcherVerbose = await config.GetValueAsync(KeyLogLauncherVerbose, false);

        return new GameLoggingOptions(logClient, separate, logLoader, logDebug, logTrace, launcherFile, launcherVerbose);
    }

    public static async Task SaveAsync(ConfigRepository config, GameLoggingOptions options)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(options);

        await config.SetValueAsync(KeyLogClient, options.LogClient);
        await config.SetValueAsync(KeySeparateModLogger, options.SeparateModLogger);
        await config.SetValueAsync(KeyLogLoader, options.LogLoader);
        await config.SetValueAsync(KeyLogLoaderDebug, options.LogLoaderDebug);
        await config.SetValueAsync(KeyLogLoaderTrace, options.LogLoaderTrace);
        await config.SetValueAsync(KeyLogLauncherFile, options.LogLauncherFile);
        await config.SetValueAsync(KeyLogLauncherVerbose, options.LogLauncherVerbose);
    }
}

