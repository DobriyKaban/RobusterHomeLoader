using Avalonia;
using Robuster.App.Logging;
using Robuster.App.Services;
using Robuster.Core.Paths;
using Serilog;

namespace Robuster.App;

internal class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        using var singleInstance = SingleInstanceBridge.AcquireOrForward(args);
        if (!singleInstance.IsPrimary)
            return;

        bool isDebug = args.Any(a => a.Equals("--debug", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("--console", StringComparison.OrdinalIgnoreCase) ||
                                     a.Equals("-d", StringComparison.OrdinalIgnoreCase)) ||
                       Environment.GetEnvironmentVariable("ROBUSTER_DEBUG") == "1";

        if (isDebug)
        {
            WindowsConsoleHelper.InitializeConsole();
        }

        LauncherPaths.EnsureDirectories();

        var logConfig = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(LauncherRuntimeLogging.LevelSwitch)
            .WriteTo.Sink(LauncherLogFeed.Instance)
            .WriteTo.Sink(LauncherRuntimeLogging.CreateFileSink(Path.Combine(LauncherPaths.DirLogs, "launcher-.log")));

        if (isDebug)
        {
            logConfig.WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}");
        }

        Log.Logger = logConfig.CreateLogger();

        try
        {
            Log.Information("Starting RobusterHomeLoader... (DebugConsole={DebugConsole})", isDebug);
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Unhandled exception in application");
            if (isDebug)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("\n===============================================================================");
                Console.WriteLine("                       APPLICATION FATAL ERROR OCCURRED                         ");
                Console.WriteLine("===============================================================================");
                Console.WriteLine(ex.ToString());
                Console.WriteLine("===============================================================================");
                Console.ResetColor();
                Console.WriteLine("\n[DEBUG] Press any key to exit...");
                try { Console.ReadKey(); } catch { }
            }
            throw;
        }
        finally
        {
            Log.CloseAndFlush();
            LauncherRuntimeLogging.FileSink.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
