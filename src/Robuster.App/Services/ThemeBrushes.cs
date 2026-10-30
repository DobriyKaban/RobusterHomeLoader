using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Robuster.App.Services;

public static class ThemeBrushes
{
    public static IBrush Resolve(string key, string fallbackHex)
    {
        if (Application.Current?.TryFindResource(key, out var resource) == true && resource is IBrush brush)
            return brush;
        return Brush.Parse(fallbackHex);
    }
}
