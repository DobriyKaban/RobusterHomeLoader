using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace Robuster.App.Services;

public static class ClipboardHelper
{
    public static async Task<bool> SetTextAsync(string text)
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
                desktop.MainWindow?.Clipboard != null)
            {
                await desktop.MainWindow.Clipboard.SetTextAsync(text);
                return true;
            }
        }
        catch
        {
            // Suppress clipboard access errors gracefully
        }
        return false;
    }
}
