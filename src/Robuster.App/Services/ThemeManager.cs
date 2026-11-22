using Avalonia;
using Avalonia.Media;
using Robuster.Core.Storage;

namespace Robuster.App.Services;

public sealed record ThemePreset(string Name, string AccentHex, string BackgroundHex, string SoulHex);

public sealed record FontOption(string Key, string DisplayName, string FamilyUri);

public static class ThemeManager
{
    public const string DefaultAccentHex = "#7752B8";
    public const string DefaultBackgroundHex = "#09080E";
    public const string DefaultSoulTintHex = "#BCA0EE";
    public const double DefaultSoulOpacity = 1.0;

    private static ConfigRepository? _config;

    public static readonly ThemePreset[] Presets =
    [
        new("Nebula", DefaultAccentHex, DefaultBackgroundHex, DefaultSoulTintHex),
        new("Aqua", "#2E8FB8", "#080D12", "#8FD4EE"),
        new("Emerald", "#2E9E6B", "#08110C", "#8FE0B6"),
        new("Sakura", "#C25E9C", "#110A0E", "#F0A8D0"),
        new("Ember", "#C4632E", "#110C08", "#F0B48F"),
        new("Void", "#5B5F8C", "#05060A", "#A9B2E8")
    ];

    public const string DefaultFontKey = "plex";

    public static readonly FontOption[] Fonts =
    [
        new("plex", "IBM Plex Sans", "avares://Robuster.App/Assets/Fonts#IBM Plex Sans"),
        new("ntype82", "NType 82 · Nothing", "avares://Robuster.App/Assets/Fonts#NType 82"),
        new("ndot55", "Ndot 55 · Nothing Dot", "avares://Robuster.App/Assets/Fonts#Ndot 55"),
        new("spacegrotesk", "Space Grotesk", "avares://Robuster.App/Assets/Fonts#Space Grotesk")
    ];

    public static string CurrentFontKey { get; private set; } = DefaultFontKey;

    public static void ApplyFont(string key)
    {
        var option = Fonts.FirstOrDefault(f => f.Key == key) ?? Fonts[0];
        CurrentFontKey = option.Key;
        if (Application.Current == null) return;
        Application.Current.Resources["AppFont"] = new FontFamily(option.FamilyUri);
    }

    public static void SaveFont(string key)
    {
        _config?.SetValueAsync("theme.font", key);
    }

    public static void Init(ConfigRepository config)
    {
        _config = config;
        ApplyAll(
            LoadHex("theme.accent", DefaultAccentHex),
            LoadHex("theme.background", DefaultBackgroundHex),
            LoadHex("theme.soulTint", DefaultSoulTintHex),
            LoadDouble("theme.soulOpacity", DefaultSoulOpacity));
        ApplyFont(LoadString("theme.font", DefaultFontKey));
    }

    public static void ApplyAll(string accentHex, string backgroundHex, string soulTintHex, double soulOpacity)
    {
        ApplyAccent(Color.Parse(accentHex));
        ApplyBackground(Color.Parse(backgroundHex));

        if (Application.Current == null) return;
        Application.Current.Resources["SoulTint"] = Color.Parse(soulTintHex);
        Application.Current.Resources["SoulOpacity"] = Math.Clamp(soulOpacity, 0.1, 1.0);
    }

    public static void ApplyAccent(Color accent)
    {
        SetBrush("Accent", accent);
        SetBrush("AccentHover", Lighten(accent, 0.10));
        SetBrush("AccentActive", Darken(accent, 0.14));
        SetBrush("AccentInk", Lighten(accent, 0.34));
        SetBrush("AccentDimBorder", Lighten(Darken(accent, 0.05), 0.08));
        SetBrush("AccentSoftBorder", Darken(accent, 0.16));
        SetBrush("AccentTintBg", Darken(accent, 0.42));
        SetBrush("SelBg", Darken(accent, 0.38));
        SetBrush("SelBorder", Lighten(accent, 0.22));
        SetBrush("Brass", Lighten(accent, 0.30));
        SetBrush("FocusBorder", Lighten(accent, 0.42));
    }

    public static void ApplyBackground(Color background)
    {
        SetBrush("BgBase", background);
        SetBrush("Field", Scaled(background, 1.55));
        SetBrush("Rail", Scaled(background, 1.55));
        SetBrush("RailHover", Scaled(background, 3.4));
        SetBrush("RailSelected", Scaled(background, 5.0));
        SetBrush("RailBorder", Scaled(background, 4.4));
        SetBrush("Card", Scaled(background, 1.85));
        SetBrush("CardHover", Scaled(background, 2.35));
        SetBrush("Inset", Scaled(background, 2.6));
        SetBrush("InsetHover", Scaled(background, 3.2));
        SetBrush("BorderSubtle", Scaled(background, 4.4));
        SetBrush("BorderDefault", Scaled(background, 6.4));
        SetBrush("BorderStrong", Scaled(background, 10.0));
    }

    public static void Save(string accentHex, string backgroundHex, string soulTintHex, double soulOpacity)
    {
        if (_config == null) return;
        _config.SetValueAsync("theme.accent", accentHex);
        _config.SetValueAsync("theme.background", backgroundHex);
        _config.SetValueAsync("theme.soulTint", soulTintHex);
        _config.SetValueAsync("theme.soulOpacity", soulOpacity.ToString("F2"));
    }

    private static string LoadHex(string key, string fallback)
    {
        try
        {
            var value = _config?.GetValueAsync(key, fallback).GetAwaiter().GetResult();
            Color.Parse(value ?? fallback);
            return value ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static string LoadString(string key, string fallback)
    {
        try
        {
            return _config?.GetValueAsync(key, fallback).GetAwaiter().GetResult() ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static double LoadDouble(string key, double fallback)
    {
        try
        {
            var raw = _config?.GetValueAsync(key, fallback.ToString("F2")).GetAwaiter().GetResult();
            return double.TryParse(raw, out var parsed) ? parsed : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static void SetBrush(string key, Color color)
    {
        if (Application.Current != null)
            Application.Current.Resources[key] = new SolidColorBrush(color);
    }

    public static Color Scaled(Color color, double factor) => Color.FromRgb(
        (byte)Math.Clamp((int)(color.R * factor), 0, 255),
        (byte)Math.Clamp((int)(color.G * factor), 0, 255),
        (byte)Math.Clamp((int)(color.B * factor), 0, 255));

    private static Color Lighten(Color color, double amount)
    {
        ToHsl(color, out var h, out var s, out var l);
        return FromHsl(h, s, Math.Min(1.0, l + amount * (1.0 - l)));
    }

    private static Color Darken(Color color, double amount)
    {
        ToHsl(color, out var h, out var s, out var l);
        return FromHsl(h, s, Math.Max(0.0, l * (1.0 - amount)));
    }

    private static void ToHsl(Color color, out double h, out double s, out double l)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2.0;

        if (max == min)
        {
            h = s = 0;
            return;
        }

        var d = max - min;
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        if (max == r) h = ((g - b) / d + (g < b ? 6.0 : 0.0)) / 6.0;
        else if (max == g) h = ((b - r) / d + 2.0) / 6.0;
        else h = ((r - g) / d + 4.0) / 6.0;
    }

    private static Color FromHsl(double h, double s, double l)
    {
        if (s == 0)
        {
            var gray = (byte)(l * 255);
            return Color.FromRgb(gray, gray, gray);
        }

        var q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        var p = 2.0 * l - q;

        static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1.0;
            if (t > 1) t -= 1.0;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        return Color.FromRgb(
            (byte)(HueToRgb(p, q, h + 1.0 / 3.0) * 255),
            (byte)(HueToRgb(p, q, h) * 255),
            (byte)(HueToRgb(p, q, h - 1.0 / 3.0) * 255));
    }
}
