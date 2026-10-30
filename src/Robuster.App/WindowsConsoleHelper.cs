using System.Runtime.InteropServices;

namespace Robuster.App;

internal static class WindowsConsoleHelper
{
    private const int ATTACH_PARENT_PROCESS = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeConsole();

    public static void InitializeConsole()
    {
        if (!OperatingSystem.IsWindows()) return;

        // Try attaching to the parent console (e.g. if invoked from cmd.exe or a .bat script).
        // If not running inside an existing console, allocate a new dedicated console window.
        if (!AttachConsole(ATTACH_PARENT_PROCESS))
        {
            AllocConsole();
        }

        // Reconnect standard I/O streams to the console handle
        var stdOut = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var stdErr = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
        Console.SetOut(stdOut);
        Console.SetError(stdErr);

        Console.Title = "RobusterHomeLoader [DEBUG CONSOLE]";
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("===============================================================================");
        Console.WriteLine("   [NT-SYSTEM] ROBUSTER HOME LOADER - DEBUG CONSOLE & LIVE LOG STREAM");
        Console.WriteLine("   Process: RobusterHomeLoader.exe (Space Station 14 Launcher)");
        Console.WriteLine("   Console Output & Serilog stream active. Real-time diagnostic logs below.");
        Console.WriteLine("===============================================================================");
        Console.ResetColor();
    }
}
