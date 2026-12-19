using System.Runtime.Versioning;
using Microsoft.Win32;
using Robuster.Core.Storage;

namespace Robuster.App.Services;

public static class ProtocolHandlerService
{
    private const string AutoRegisteredKey = "protocol.ss14.autoRegistered";
    private static readonly string[] Schemes = ["ss14", "ss14s"];

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static bool AreProtocolsRegistered()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var exePath = ResolveLauncherExecutable();
        if (string.IsNullOrEmpty(exePath)) return false;

        foreach (var scheme in Schemes)
        {
            if (!IsSchemeRegisteredTo(scheme, exePath))
                return false;
        }

        return true;
    }

    public static bool TryRegisterProtocols(out string message)
    {
        if (!OperatingSystem.IsWindows())
        {
            message = "Регистрация ss14:// протокола поддерживается только на Windows.";
            return false;
        }

        var exePath = ResolveLauncherExecutable();
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
        {
            message = "Не удалось определить путь к исполняемому файлу лаунчера.";
            return false;
        }

        try
        {
            RegisterWindowsSchemes(exePath);
            message = "Ссылки ss14:// и ss14s:// привязаны к RobusterHomeLoader.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Не удалось зарегистрировать протокол: {ex.Message}";
            return false;
        }
    }

    public static void EnsureRegisteredOnce(ConfigRepository config)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var done = config.GetValueAsync(AutoRegisteredKey, false).GetAwaiter().GetResult();
            if (done) return;

            var exePath = ResolveLauncherExecutable();
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath) &&
                Path.GetFileName(exePath).StartsWith("Robuster", StringComparison.OrdinalIgnoreCase))
            {
                RegisterWindowsSchemes(exePath);
            }

            config.SetValueAsync(AutoRegisteredKey, true).GetAwaiter().GetResult();
        }
        catch
        {
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsSchemeRegisteredTo(string scheme, string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{scheme}\shell\open\command");
            var val = key?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(val)) return false;
            return val.Contains(exePath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindowsSchemes(string exePath)
    {
        foreach (var scheme in Schemes)
        {
            using var root = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{scheme}");
            root.SetValue(null, $"URL:Space Station 14 ({scheme})");
            root.SetValue("URL Protocol", string.Empty);

            using var icon = root.CreateSubKey("DefaultIcon");
            icon.SetValue(null, $"\"{exePath}\",0");

            using var cmd = root.CreateSubKey(@"shell\open\command");
            cmd.SetValue(null, $"\"{exePath}\" \"%1\"");
        }
    }

    private static string? ResolveLauncherExecutable()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path)) return null;
        return Path.GetFullPath(path);
    }
}

