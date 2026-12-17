using System.IO;
using Avalonia;
using Avalonia.Media;
using Robuster.Core.Paths;
using Robuster.Core.Storage;
using Robuster.Extensibility;

namespace Robuster.App.Services;

public sealed record ThemePreset(string Name, string AccentHex, string BackgroundHex, string SoulHex, double SoulOpacity = 1.0);

file sealed record ThemeFileModel(string Name, string AccentHex, string BackgroundHex, string SoulHex, double SoulOpacity);

file static class ThemeFile
{
    public static ThemePreset? Read(string path)
    {
        try
        {
            var m = System.Text.Json.JsonSerializer.Deserialize<ThemeFileModel>(File.ReadAllText(path));
            if (m == null || string.IsNullOrWhiteSpace(m.Name)) return null;
            Color.Parse(m.AccentHex);
            Color.Parse(m.BackgroundHex);
            Color.Parse(m.SoulHex);
            return new ThemePreset(m.Name, m.AccentHex, m.BackgroundHex, m.SoulHex, Math.Clamp(m.SoulOpacity, 0.1, 1.0));
        }
        catch { return null; }
    }

    public static void Write(string path, ThemePreset preset)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new ThemeFileModel(preset.Name, preset.AccentHex, preset.BackgroundHex, preset.SoulHex, preset.SoulOpacity), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}

public sealed record FontOption(string Key, string DisplayName, string FamilyUri);

public static class ThemeManager
{
    public const string DefaultAccentHex = "#5EEAD4";
    public const string DefaultBackgroundHex = "#06080D";
    public const string DefaultSoulTintHex = "#5EEAD4";
    public const double DefaultSoulOpacity = 0.70;

    private static ConfigRepository? _config;
    private static IEventBus? _eventBus;
    private static readonly List<ThemePreset> _addonPresets = [];
    private static readonly List<ThemePreset> _filePresets = [];

    public static void AttachEventBus(IEventBus eventBus) => _eventBus = eventBus;

    public static readonly ThemePreset[] BuiltInPresets =
    [
        new("Aurora", DefaultAccentHex, DefaultBackgroundHex, DefaultSoulTintHex, DefaultSoulOpacity),
        new("Ice", "#7DD3FC", "#06090F", "#7DD3FC", 0.70),
        new("Lime", "#A3E635", "#070B06", "#A3E635", 0.65),
        new("Ember", "#FB923C", "#0D0806", "#FB923C", 0.70),
        new("Violet", "#A78BFA", "#08070E", "#A78BFA", 0.75),
        new("Rose", "#FB7185", "#0D070A", "#FB7185", 0.70),
        new("Nebula", "#7752B8", "#09080E", "#BCA0EE", 0.85),
        new("Aqua", "#2E8FB8", "#080D12", "#8FD4EE", 0.80)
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

    public static IReadOnlyList<ThemePreset> Presets => [.. BuiltInPresets, .. _addonPresets, .. _filePresets];

    public static void RegisterExternalThemes(IEnumerable<ThemeContribution> themes)
    {
        _addonPresets.Clear();
        foreach (var t in themes)
            _addonPresets.Add(new ThemePreset(t.Name, t.AccentHex, t.BackgroundHex, t.SoulTintHex, t.SoulOpacity));
    }

    public static void LoadThemeFiles(string directory)
    {
        _filePresets.Clear();
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.GetFiles(directory, "*.json"))
            {
                var preset = ThemeFile.Read(file);
                if (preset != null) _filePresets.Add(preset);
            }
        }
        catch { }
    }

    public static void Init(ConfigRepository config)
    {
        _config = config;
        LoadThemeFiles(LauncherPaths.DirThemes);
        ApplyAll(
            LoadHex("theme.accent", DefaultAccentHex),
            LoadHex("theme.background", DefaultBackgroundHex),
            LoadHex("theme.soulTint", DefaultSoulTintHex),
            LoadDouble("theme.soulOpacity", DefaultSoulOpacity));
        ApplyFont(LoadString("theme.font", DefaultFontKey));
    }

    public static void SavePresetId(string id)
    {
        _config?.SetValueAsync("theme.preset", id);
    }

    public static void ExportTheme(string path, ThemePreset preset)
    {
        ThemeFile.Write(path, preset);
    }

    public static void ApplyAll(string accentHex, string backgroundHex, string soulTintHex, double soulOpacity)
    {
        ApplyAccent(Color.Parse(accentHex));
        ApplyBackground(Color.Parse(backgroundHex));

        if (Application.Current == null) return;
        var soul = Color.Parse(soulTintHex);
        var clampedOpacity = Math.Clamp(soulOpacity, 0.1, 1.0);
        Application.Current.Resources["SoulTint"] = soul;
        Application.Current.Resources["SoulOpacity"] = clampedOpacity;
        UpdateGlowBrush(soul, clampedOpacity);
    }

    public static void ApplyPreset(ThemePreset preset)
    {
        ApplyAll(preset.AccentHex, preset.BackgroundHex, preset.SoulHex, preset.SoulOpacity);
        _eventBus?.Publish(new ThemeChangedEvent(preset.Name));
    }

    public static void ApplyAccent(Color accent)
    {
        var accentInk = Mix(accent, Colors.White, 0.42);
        var accentBorder = Mix(accent, Colors.Black, 0.42);
        var accentTint = Mix(accent, Colors.Black, 0.76);
        var luminance = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255.0;
        var onAccent = luminance > 0.55 ? Mix(accent, Colors.Black, 0.88) : Colors.White;

        SetBrush("Accent", accent);
        SetBrush("AccentHover", accentInk);
        SetBrush("AccentActive", accentBorder);
        SetBrush("AccentInk", accentInk);
        SetBrush("OnAccent", onAccent);
        SetBrush("AccentDimBorder", Lighten(Darken(accent, 0.05), 0.08));
        SetBrush("AccentSoftBorder", accentBorder);
        SetBrush("AccentTintBg", accentTint);
        SetBrush("SelBg", accentTint);
        SetBrush("SelBorder", accentBorder);
        SetBrush("Brass", accentInk);
        SetBrush("FocusBorder", accentInk);

        SetBrush("SliderThumbBackground", accent);
        SetBrush("SliderThumbBackgroundPointerOver", accentInk);
        SetBrush("SliderThumbBackgroundPressed", accentBorder);
        SetBrush("SliderTrackValueFill", accent);
        SetBrush("SliderTrackValueFillPointerOver", accentInk);
        SetBrush("SliderTrackValueFillPressed", accent);

        SetBrush("ToggleSwitchFillOn", accent);
        SetBrush("ToggleSwitchStrokeOn", accent);
        SetBrush("ToggleSwitchFillOnPointerOver", accentInk);
        SetBrush("ToggleSwitchStrokeOnPointerOver", accentInk);
        SetBrush("ToggleSwitchFillOnPressed", accentBorder);
        SetBrush("ToggleSwitchStrokeOnPressed", accentBorder);
        SetBrush("ToggleSwitchKnobFillOn", onAccent);
        SetBrush("ToggleSwitchKnobFillOnPointerOver", onAccent);
        SetBrush("ToggleSwitchStrokeOffPointerOver", accentBorder);
        SetBrush("ToggleButtonBackgroundChecked", accentTint);
        SetBrush("ToggleButtonBackgroundCheckedPointerOver", accentTint);
        SetBrush("ToggleButtonBackgroundCheckedPressed", accentTint);
    }

    public static void ApplyBackground(Color background)
    {
        var panel = Mix(background, Color.Parse("#0B0E15"), 0.55);
        var card = Mix(background, Color.Parse("#111622"), 0.75);
        var cardHover = Mix(background, Color.Parse("#171E2E"), 0.80);
        var inset = Mix(background, Color.Parse("#080B11"), 0.65);
        var line = Mix(background, Color.Parse("#1C2231"), 0.82);
        var lineBright = Mix(background, Color.Parse("#2B344A"), 0.85);

        SetBrush("BgBase", background);
        SetBrush("Field", inset);
        SetBrush("TextBoxBg", inset);
        SetBrush("Rail", panel);
        SetBrush("RailHover", card);
        SetBrush("RailSelected", cardHover);
        SetBrush("RailBorder", line);
        SetBrush("Card", card);
        SetBrush("CardHover", cardHover);
        SetBrush("Inset", inset);
        SetBrush("InsetHover", cardHover);
        SetBrush("TransparentCard", Color.FromArgb(0, cardHover.R, cardHover.G, cardHover.B));
        SetBrush("TransparentRail", Color.FromArgb(0, card.R, card.G, card.B));
        SetBrush("TransparentDanger", Color.FromArgb(0, 0xE5, 0x56, 0x76));
        SetBrush("ButtonBackgroundPointerOver", cardHover);
        SetBrush("ButtonBackgroundPressed", inset);
        SetBrush("ToggleButtonBackgroundPointerOver", card);
        SetBrush("ToggleButtonBackgroundPressed", inset);
        SetBrush("BorderSubtle", line);
        SetBrush("BorderDefault", lineBright);
        SetBrush("BorderStrong", Mix(lineBright, Colors.White, 0.22));
    }

    private static void UpdateGlowBrush(Color soul, double opacity)
    {
        if (Application.Current?.Resources["GlowBrush"] is RadialGradientBrush glow && glow.GradientStops.Count >= 3)
        {
            var alphaTop = (byte)Math.Clamp((int)(0x38 * opacity), 0, 255);
            var alphaMid = (byte)Math.Clamp((int)(0x12 * opacity), 0, 255);
            glow.GradientStops[0].Color = Color.FromArgb(alphaTop, soul.R, soul.G, soul.B);
            glow.GradientStops[1].Color = Color.FromArgb(alphaMid, soul.R, soul.G, soul.B);
            glow.GradientStops[2].Color = Color.FromArgb(0x00, soul.R, soul.G, soul.B);
        }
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
        catch { return fallback; }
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
        catch { return fallback; }
    }

    private static void SetBrush(string key, Color color)
    {
        if (Application.Current != null) Application.Current.Resources[key] = new SolidColorBrush(color);
    }

    private static Color Mix(Color from, Color to, double amount) => Color.FromRgb(
        (byte)Math.Clamp(from.R + (to.R - from.R) * amount, 0, 255),
        (byte)Math.Clamp(from.G + (to.G - from.G) * amount, 0, 255),
        (byte)Math.Clamp(from.B + (to.B - from.B) * amount, 0, 255));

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

        if (max == min) { h = s = 0; return; }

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
