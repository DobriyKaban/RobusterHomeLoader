using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Services;
using Robuster.Core;
using Robuster.Core.Paths;
using Robuster.Core.Storage;
using Robuster.Engine;

namespace Robuster.App.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly ConfigRepository _config;
    private readonly Func<bool> _canClearCache;
    private bool _suppressThemeSave;

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isGeneralTab = true;
    [ObservableProperty] private bool _isThemeTab;
    [ObservableProperty] private bool _isContentTab;

    [ObservableProperty] private string? _contentProfileSummary;
    [ObservableProperty] private string? _orphanSummary;
    [ObservableProperty] private bool _isOrphanConfirmationVisible;
    [ObservableProperty] private bool _isEnginesConfirmationVisible;
    [ObservableProperty] private ObservableCollection<EngineItemViewModel> _engines = [];
    [ObservableProperty] private string _launcherVersion = Constants.LauncherVersion;
    [ObservableProperty] private string _userDataDir = LauncherPaths.DirUserData;
    [ObservableProperty] private string _localDataDir = LauncherPaths.DirLocalData;
    [ObservableProperty] private string _enginesDir = LauncherPaths.DirEngines;
    [ObservableProperty] private string _logsDir = LauncherPaths.DirLogs;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private bool _isCacheConfirmationVisible;

    [ObservableProperty] private bool _isRussian = true;
    [ObservableProperty] private bool _isEnglish;
    [ObservableProperty] private Color _accentColor = Color.Parse(ThemeManager.DefaultAccentHex);
    [ObservableProperty] private Color _backgroundColor = Color.Parse(ThemeManager.DefaultBackgroundHex);
    [ObservableProperty] private Color _soulTint = Color.Parse(ThemeManager.DefaultSoulTintHex);
    [ObservableProperty] private double _soulOpacity = ThemeManager.DefaultSoulOpacity;

    public IReadOnlyList<ThemePreset> Presets => ThemeManager.Presets;

    public SettingsViewModel(ConfigRepository? config = null, Func<bool>? canClearCache = null)
    {
        _config = config ?? new ConfigRepository(new DatabaseService());
        _canClearCache = canClearCache ?? (() => true);
        var saved = LoadLanguage();
        IsRussian = saved != Loc.English;
        IsEnglish = saved == Loc.English;
        _ = LoadThemeAsync();
    }

    [RelayCommand]
    public void SelectGeneralTab() => SelectedTab = 0;

    [RelayCommand]
    public void SelectThemeTab() => SelectedTab = 1;

    [RelayCommand]
    public void SelectContentTab()
    {
        SelectedTab = 2;
        _ = RefreshStorageAsync();
    }

    partial void OnSelectedTabChanged(int value)
    {
        IsGeneralTab = value == 0;
        IsThemeTab = value == 1;
        IsContentTab = value == 2;
    }

    [RelayCommand]
    public async Task RefreshStorageAsync()
    {
        try
        {
            var profile = await Task.Run(StorageDoctor.GetContentProfile);
            ContentProfileSummary = Loc.Current == Loc.English
                ? $"Versions: {profile.VersionCount} • Files in DB: {profile.BlobCount} • Content: {TimeFormat.SizeLabel(profile.TotalBlobBytes)} • DB file: {TimeFormat.SizeLabel(profile.DatabaseFileBytes)}"
                : $"Версий: {profile.VersionCount} • Файлов в базе: {profile.BlobCount} • Контент: {TimeFormat.SizeLabel(profile.TotalBlobBytes)} • Файл базы: {TimeFormat.SizeLabel(profile.DatabaseFileBytes)}";
            OrphanSummary = profile.OrphanBlobCount > 0
                ? (Loc.Current == Loc.English
                    ? $"Orphaned blobs: {profile.OrphanBlobCount} ({TimeFormat.SizeLabel(profile.OrphanBlobBytes)})"
                    : $"Осиротевших блобов: {profile.OrphanBlobCount} ({TimeFormat.SizeLabel(profile.OrphanBlobBytes)})")
                : (Loc.Current == Loc.English ? "No orphaned blobs" : "Осиротевших блобов нет");

            var engines = await Task.Run(StorageDoctor.GetEngineProfiles);
            Engines = new ObservableCollection<EngineItemViewModel>(
                engines.Select(e => new EngineItemViewModel { Profile = e }));
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Storage check failed: {ex.Message}";
        }
    }

    [RelayCommand]
    public void RequestCleanOrphans() => IsOrphanConfirmationVisible = true;

    [RelayCommand]
    public void CancelCleanOrphans() => IsOrphanConfirmationVisible = false;

    [RelayCommand]
    public async Task ConfirmCleanOrphansAsync()
    {
        IsOrphanConfirmationVisible = false;
        try
        {
            var freed = await Task.Run(StorageDoctor.CleanOrphanBlobsAsync);
            HasError = false;
            StatusMessage = Loc.Current == Loc.English
                ? $"Freed {TimeFormat.SizeLabel(freed)} of orphaned data"
                : $"Освобождено {TimeFormat.SizeLabel(freed)} осиротевших данных";
            await RefreshStorageAsync();
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Failed: {ex.Message}";
        }
    }

    [RelayCommand]
    public void RequestClearAllEngines() => IsEnginesConfirmationVisible = true;

    [RelayCommand]
    public void CancelClearAllEngines() => IsEnginesConfirmationVisible = false;

    [RelayCommand]
    public async Task ConfirmClearAllEnginesAsync()
    {
        if (!_canClearCache())
        {
            IsEnginesConfirmationVisible = false;
            HasError = true;
            StatusMessage = Loc.Current == Loc.English
                ? "Close the running game first"
                : "Сначала закройте запущенную игру";
            return;
        }
        IsEnginesConfirmationVisible = false;
        try
        {
            await Task.Run(StorageDoctor.ClearAllEngines);
            HasError = false;
            StatusMessage = Loc.Current == Loc.English ? "All engines deleted" : "Все движки удалены";
            await RefreshStorageAsync();
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Failed: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task DeleteEngineAsync(string? version)
    {
        if (string.IsNullOrEmpty(version)) return;
        try
        {
            await Task.Run(() => StorageDoctor.DeleteEngine(version));
            await RefreshStorageAsync();
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Failed: {ex.Message}";
        }
    }

    [RelayCommand]
    public void SelectRussian() => ApplyLanguage(Loc.Russian);

    [RelayCommand]
    public void SelectEnglish() => ApplyLanguage(Loc.English);

    private void ApplyLanguage(string language)
    {
        Loc.SetLanguage(language);
        IsRussian = language != Loc.English;
        IsEnglish = language == Loc.English;
        _ = _config.SetValueAsync("ui.language", language);
    }

    private string LoadLanguage()
    {
        try
        {
            return _config.GetValueAsync("ui.language", Loc.Russian).GetAwaiter().GetResult() ?? Loc.Russian;
        }
        catch
        {
            return Loc.Russian;
        }
    }

    private async Task LoadThemeAsync()
    {
        _suppressThemeSave = true;
        try
        {
            AccentColor = Color.Parse(await _config.GetValueAsync("theme.accent", ThemeManager.DefaultAccentHex));
            BackgroundColor = Color.Parse(await _config.GetValueAsync("theme.background", ThemeManager.DefaultBackgroundHex));
            SoulTint = Color.Parse(await _config.GetValueAsync("theme.soulTint", ThemeManager.DefaultSoulTintHex));
            SoulOpacity = await _config.GetValueAsync("theme.soulOpacity", ThemeManager.DefaultSoulOpacity);
        }
        catch
        {
            AccentColor = Color.Parse(ThemeManager.DefaultAccentHex);
            BackgroundColor = Color.Parse(ThemeManager.DefaultBackgroundHex);
            SoulTint = Color.Parse(ThemeManager.DefaultSoulTintHex);
            SoulOpacity = ThemeManager.DefaultSoulOpacity;
        }
        finally
        {
            _suppressThemeSave = false;
        }
    }

    partial void OnAccentColorChanged(Color value) => ApplyTheme();
    partial void OnBackgroundColorChanged(Color value) => ApplyTheme();
    partial void OnSoulTintChanged(Color value) => ApplyTheme();
    partial void OnSoulOpacityChanged(double value) => ApplyTheme();

    private void ApplyTheme()
    {
        if (_suppressThemeSave) return;
        var accentHex = ToHex(AccentColor);
        var bgHex = ToHex(BackgroundColor);
        var soulHex = ToHex(SoulTint);
        ThemeManager.ApplyAll(accentHex, bgHex, soulHex, SoulOpacity);
        ThemeManager.Save(accentHex, bgHex, soulHex, SoulOpacity);
    }

    [RelayCommand]
    public void ApplyPreset(string presetName)
    {
        var preset = ThemeManager.Presets.FirstOrDefault(p => p.Name == presetName);
        if (preset.Name == null) return;
        AccentColor = Color.Parse(preset.AccentHex);
        BackgroundColor = Color.Parse(preset.BackgroundHex);
        SoulTint = Color.Parse(preset.SoulHex);
    }

    [RelayCommand]
    public void ResetTheme()
    {
        AccentColor = Color.Parse(ThemeManager.DefaultAccentHex);
        BackgroundColor = Color.Parse(ThemeManager.DefaultBackgroundHex);
        SoulTint = Color.Parse(ThemeManager.DefaultSoulTintHex);
        SoulOpacity = ThemeManager.DefaultSoulOpacity;
    }

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    [RelayCommand]
    public void OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Не удалось открыть папку: {ex.Message}";
        }
    }

    [RelayCommand]
    public void ClearContentCache()
    {
        HasError = false;
        StatusMessage = null;
        IsCacheConfirmationVisible = true;
    }

    [RelayCommand]
    public void CancelClearContentCache() => IsCacheConfirmationVisible = false;

    [RelayCommand]
    public void ConfirmClearContentCache()
    {
        if (!IsCacheConfirmationVisible) return;
        if (!_canClearCache())
        {
            HasError = true;
            StatusMessage = "Кэш нельзя очистить во время загрузки или запущенной игры. Закройте игру и повторите попытку.";
            return;
        }
        try
        {
            StorageDoctor.ClearContentCache();
            IsCacheConfirmationVisible = false;
            HasError = false;
            StatusMessage = "Кэш серверов очищен. При следующем подключении файлы загрузятся заново.";
            _ = RefreshStorageAsync();
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Не удалось очистить кэш: {ex.Message}";
        }
    }
}

public partial class EngineItemViewModel : ObservableObject
{
    public required EngineProfile Profile { get; init; }
    public string Version => Profile.Version;
    public string SizeDisplay => TimeFormat.SizeLabel(Profile.ZipBytes + Profile.SigBytes);
    public string LastUsedDisplay => TimeFormat.TimeAgo(Profile.LastUsed);
}
