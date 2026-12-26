using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Robuster.App.Services;

public static class ShellOpen
{
    public static void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return;
        Open(uri.AbsoluteUri);
    }

    public static void RevealInFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", path } });
            return;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", path } });
            return;
        }

        Open(Path.GetDirectoryName(path) ?? path);
    }

    public static void Open(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            var info = File.Exists("/usr/bin/xdg-open")
                ? new ProcessStartInfo("xdg-open")
                : new ProcessStartInfo("gio") { ArgumentList = { "open" } };
            info.ArgumentList.Add(path);
            info.UseShellExecute = false;
            Process.Start(info);
            return;
        }

        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
