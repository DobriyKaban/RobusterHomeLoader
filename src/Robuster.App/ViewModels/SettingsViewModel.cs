using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Logging;
using Robuster.App.Services;
using Robuster.Core;
using Robuster.Core.Auth;
using Robuster.Core.Paths;
using Robuster.Core.Storage;
using Robuster.Engine;

namespace Robuster.App.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly ConfigRepository _config;
    private readonly AccountRepository? _accounts;
    private readonly Func<Account?>? _getActiveAccount;
    private readonly Action<Account>? _setActiveAccount;
    private readonly Func<bool> _canClearCache;
    private readonly AssistantViewModel? _assistant;
    private readonly Action? _openAccounts;
    private readonly Action<string>? _openAddonSection;
    private bool _suppressThemeSave;
    private bool _suppressAssistantSave;
    private bool _suppressLoggingSave;
    private bool _suppressHwidSave;

    public IReadOnlyList<AddonSectionItem> AddonSections { get; }
    public bool HasAddonSections => AddonSections.Count > 0;

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isGameTab = true;
    [ObservableProperty] private bool _isSecurityTab;
    [ObservableProperty] private bool _isThemeTab;
    [ObservableProperty] private bool _isUpdatesTab;
    [ObservableProperty] private bool _isLoggingTab;
    [ObservableProperty] private bool _isGuestTab;
    [ObservableProperty] private bool _isMiscTab;
    [ObservableProperty] private bool _isDevTab;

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
    [ObservableProperty] private bool _isAssistantEnabled = true;
    [ObservableProperty] private Color _accentColor = Color.Parse(ThemeManager.DefaultAccentHex);
    [ObservableProperty] private Color _backgroundColor = Color.Parse(ThemeManager.DefaultBackgroundHex);
    [ObservableProperty] private Color _soulTint = Color.Parse(ThemeManager.DefaultSoulTintHex);
    [ObservableProperty] private double _soulOpacity = ThemeManager.DefaultSoulOpacity;
    [ObservableProperty] private string _accentHexInput = ThemeManager.DefaultAccentHex;
    [ObservableProperty] private string _backgroundHexInput = ThemeManager.DefaultBackgroundHex;
    [ObservableProperty] private string _soulHexInput = ThemeManager.DefaultSoulTintHex;
    [ObservableProperty] private bool _isParticleOrbs = true;
    [ObservableProperty] private bool _isParticleImages;
    [ObservableProperty] private bool _isManualCrop;
    [ObservableProperty] private bool _isFontPlex = true;
    [ObservableProperty] private bool _isFontNType;
    [ObservableProperty] private bool _isFontNdot;
    [ObservableProperty] private bool _isFontSpace;
    private bool _suppressFont;
    [ObservableProperty] private int _particleImageCount;
    [ObservableProperty] private string? _particleStatusMessage;
    [ObservableProperty] private ObservableCollection<ParticleImageItem> _particleImageItems = [];

    [ObservableProperty] private bool _logClient;
    [ObservableProperty] private bool _separateModLogger;
    [ObservableProperty] private bool _logLoader;
    [ObservableProperty] private bool _logLoaderDebug;
    [ObservableProperty] private bool _logLoaderTrace;
    [ObservableProperty] private bool _logLauncherFile = true;
    [ObservableProperty] private bool _logLauncherVerbose;
    [ObservableProperty] private bool _hwidEnabled;
    [ObservableProperty] private bool _hwidBindToAccount;
    [ObservableProperty] private bool _hwidDisallowAuth;
    [ObservableProperty] private string _hwidModernInput = string.Empty;
    [ObservableProperty] private string _hwidLegacyInput = string.Empty;
    [ObservableProperty] private bool _isHwidModernInvalid;
    [ObservableProperty] private bool _isHwidLegacyInvalid;
    [ObservableProperty] private string? _hwidStatusMessage;
    [ObservableProperty] private bool _hasHwidError;
    [ObservableProperty] private string _protocolStatusText = string.Empty;
    [ObservableProperty] private bool _isProtocolRegistered;

    public bool IsProtocolSupported => ProtocolHandlerService.IsSupported;

    public IReadOnlyList<ThemePreset> Presets => ThemeManager.Presets;

    public string RuntimeInfo => $".NET {Environment.Version} • {RuntimeInformation.OSDescription}";

    public SettingsViewModel(ConfigRepository? config = null, Func<bool>? canClearCache = null,
        AssistantViewModel? assistant = null, Action? openAccounts = null,
        Extensibility.AddonManager? addons = null, Action<string>? openAddonSection = null,
        AccountRepository? accounts = null, Func<Account?>? getActiveAccount = null,
        Action<Account>? setActiveAccount = null)
    {
        _config = config ?? new ConfigRepository(new DatabaseService());
        _accounts = accounts;
        _getActiveAccount = getActiveAccount;
        _setActiveAccount = setActiveAccount;
        _canClearCache = canClearCache ?? (() => true);
        _assistant = assistant;
        _openAccounts = openAccounts;
        _openAddonSection = openAddonSection;
        AddonSections = addons?.SettingsSections
            .OrderBy(section => section.Order)
            .Select(section => new AddonSectionItem(section.Id, section.Title))
            .ToList() ?? [];

        _suppressAssistantSave = true;
        try
        {
            IsAssistantEnabled = assistant?.IsEnabled ?? LoadAssistantEnabled();
        }
        finally
        {
            _suppressAssistantSave = false;
        }

        var saved = LoadLanguage();
        IsRussian = saved != Loc.English;
        IsEnglish = saved == Loc.English;
        LoadLoggingOptions();
        LoadHwidOptions();
        RefreshProtocolStatus();
        _ = LoadThemeAsync();
        RefreshParticles();
        RefreshFontFlags();
    }

    private void LoadLoggingOptions()
    {
        _suppressLoggingSave = true;
        try
        {
            var opts = GameLoggingOptions.LoadAsync(_config).GetAwaiter().GetResult();
            LogClient = opts.LogClient;
            SeparateModLogger = opts.SeparateModLogger;
            LogLoader = opts.LogLoader;
            LogLoaderDebug = opts.LogLoaderDebug;
            LogLoaderTrace = opts.LogLoaderTrace;
            LogLauncherFile = opts.LogLauncherFile;
            LogLauncherVerbose = opts.LogLauncherVerbose;
        }
        catch
        {
        }
        finally
        {
            _suppressLoggingSave = false;
        }
    }

    private void PersistLoggingOptions()
    {
        if (_suppressLoggingSave) return;

        var current = new GameLoggingOptions(
            LogClient,
            SeparateModLogger,
            LogLoader,
            LogLoaderDebug,
            LogLoaderTrace,
            LogLauncherFile,
            LogLauncherVerbose);

        LauncherRuntimeLogging.Configure(current.LogLauncherFile, current.LogLauncherVerbose);
        _ = GameLoggingOptions.SaveAsync(_config, current);
    }

    partial void OnLogClientChanged(bool value) => PersistLoggingOptions();
    partial void OnSeparateModLoggerChanged(bool value) => PersistLoggingOptions();
    partial void OnLogLoaderChanged(bool value) => PersistLoggingOptions();
    partial void OnLogLoaderDebugChanged(bool value) => PersistLoggingOptions();
    partial void OnLogLoaderTraceChanged(bool value) => PersistLoggingOptions();
    partial void OnLogLauncherFileChanged(bool value) => PersistLoggingOptions();
    partial void OnLogLauncherVerboseChanged(bool value) => PersistLoggingOptions();

    private void LoadHwidOptions()
    {
        _suppressHwidSave = true;
        try
        {
            var opts = HwidSpooferOptions.LoadAsync(_config).GetAwaiter().GetResult();
            HwidEnabled = opts.Enabled;
            HwidBindToAccount = opts.BindToAccount;
            HwidDisallowAuth = opts.DisallowAuthHwid;

            if (opts.BindToAccount && _getActiveAccount?.Invoke() is { } account)
            {
                HwidModernInput = account.ModernHwid ?? string.Empty;
                HwidLegacyInput = account.LegacyHwid ?? string.Empty;
            }
            else
            {
                HwidModernInput = opts.ForcedModernHwid;
                HwidLegacyInput = opts.ForcedLegacyHwid;
            }

            IsHwidModernInvalid = !HwidSpooferOptions.IsValidHex(HwidModernInput);
            IsHwidLegacyInvalid = !HwidSpooferOptions.IsValidHex(HwidLegacyInput);
        }
        catch
        {
        }
        finally
        {
            _suppressHwidSave = false;
        }
    }

    private void PersistHwidFlags()
    {
        if (_suppressHwidSave) return;

        var current = new HwidSpooferOptions(
            HwidEnabled,
            HwidBindToAccount,
            HwidModernInput,
            HwidLegacyInput,
            HwidDisallowAuth);

        _ = HwidSpooferOptions.SaveAsync(_config, current);
    }

    partial void OnHwidEnabledChanged(bool value) => PersistHwidFlags();

    partial void OnHwidBindToAccountChanged(bool value)
    {
        if (_suppressHwidSave) return;
        PersistHwidFlags();
        LoadHwidOptions();
    }

    partial void OnHwidDisallowAuthChanged(bool value) => PersistHwidFlags();

    partial void OnHwidModernInputChanged(string value)
    {
        IsHwidModernInvalid = !HwidSpooferOptions.IsValidHex(value);
    }

    partial void OnHwidLegacyInputChanged(string value)
    {
        IsHwidLegacyInvalid = !HwidSpooferOptions.IsValidHex(value);
    }

    [RelayCommand]
    public async Task ApplyHwidAsync()
    {
        var modern = (HwidModernInput ?? string.Empty).Trim().ToUpperInvariant();
        var legacy = (HwidLegacyInput ?? string.Empty).Trim().ToUpperInvariant();

        IsHwidModernInvalid = !HwidSpooferOptions.IsValidHex(modern);
        IsHwidLegacyInvalid = !HwidSpooferOptions.IsValidHex(legacy);

        if (IsHwidModernInvalid || IsHwidLegacyInvalid)
        {
            HasHwidError = true;
            HwidStatusMessage = Loc.T("settings.hwid.invalid");
            return;
        }

        _suppressHwidSave = true;
        try
        {
            HwidModernInput = modern;
            HwidLegacyInput = legacy;
        }
        finally
        {
            _suppressHwidSave = false;
        }

        var options = new HwidSpooferOptions(
            HwidEnabled,
            HwidBindToAccount,
            modern,
            legacy,
            HwidDisallowAuth);

        await HwidSpooferOptions.SaveAsync(_config, options);

        if (HwidBindToAccount && _accounts != null && _getActiveAccount?.Invoke() is { } account)
        {
            await _accounts.UpdateAccountHwidsAsync(account.UserId, modern, legacy);
            _setActiveAccount?.Invoke(account with { ModernHwid = modern, LegacyHwid = legacy });
        }

        HasHwidError = false;
        HwidStatusMessage = Loc.T("settings.hwid.saved");
    }

    [RelayCommand]
    public async Task GenerateModernHwidAsync()
    {
        HwidModernInput = HwidSpooferOptions.GenerateRandomHex();
        await ApplyHwidAsync();
    }

    [RelayCommand]
    public async Task GenerateLegacyHwidAsync()
    {
        HwidLegacyInput = HwidSpooferOptions.GenerateRandomHex();
        await ApplyHwidAsync();
    }

    [RelayCommand]
    public void OpenLogFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return;
        var fullPath = Path.Combine(LogsDir, fileName);
        if (!File.Exists(fullPath))
        {
            HasError = false;
            StatusMessage = Loc.Current == Loc.English
                ? $"Log file '{fileName}' has not been created yet."
                : $"Файл лога «{fileName}» ещё не создан.";
            return;
        }

        try
        {
            ShellOpen.Open(fullPath);
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Не удалось открыть файл лога: {ex.Message}";
        }
    }

    partial void OnIsFontPlexChanged(bool value) { if (!_suppressFont && value) SelectFont(ThemeManager.DefaultFontKey); }
    partial void OnIsFontNTypeChanged(bool value) { if (!_suppressFont && value) SelectFont("ntype82"); }
    partial void OnIsFontNdotChanged(bool value) { if (!_suppressFont && value) SelectFont("ndot55"); }
    partial void OnIsFontSpaceChanged(bool value) { if (!_suppressFont && value) SelectFont("spacegrotesk"); }

    private void SelectFont(string key)
    {
        ThemeManager.ApplyFont(key);
        ThemeManager.SaveFont(key);
        RefreshFontFlags();
    }

    private void RefreshFontFlags()
    {
        _suppressFont = true;
        IsFontPlex = ThemeManager.CurrentFontKey == "plex";
        IsFontNType = ThemeManager.CurrentFontKey == "ntype82";
        IsFontNdot = ThemeManager.CurrentFontKey == "ndot55";
        IsFontSpace = ThemeManager.CurrentFontKey == "spacegrotesk";
        _suppressFont = false;
    }

    partial void OnIsAssistantEnabledChanged(bool value)
    {
        if (_suppressAssistantSave) return;

        if (_assistant != null)
            _assistant.IsEnabled = value;
        else
            _ = _config.SetValueAsync("assistant.enabled", value);
    }

    private bool LoadAssistantEnabled()
    {
        try
        {
            return _config.GetValueAsync("assistant.enabled", true).GetAwaiter().GetResult();
        }
        catch
        {
            return true;
        }
    }

    [RelayCommand]
    public void SelectGameTab() => SelectedTab = 0;

    [RelayCommand]
    public void OpenAddonSection(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id)) _openAddonSection?.Invoke(id);
    }

    [RelayCommand]
    public void SelectSecurityTab() => SelectedTab = 1;

    [RelayCommand]
    public void SelectThemeTab() => SelectedTab = 2;

    [RelayCommand]
    public void SelectUpdatesTab()
    {
        SelectedTab = 3;
        _ = RefreshStorageAsync();
    }

    [RelayCommand]
    public void SelectLoggingTab() => SelectedTab = 4;

    [RelayCommand]
    public void SelectGuestTab() => SelectedTab = 5;

    [RelayCommand]
    public void SelectMiscTab() => SelectedTab = 6;

    [RelayCommand]
    public void SelectDevTab() => SelectedTab = 7;

    [RelayCommand]
    public void OpenAccounts() => _openAccounts?.Invoke();

    partial void OnSelectedTabChanged(int value)
    {
        IsGameTab = value == 0;
        IsSecurityTab = value == 1;
        IsThemeTab = value == 2;
        IsUpdatesTab = value == 3;
        IsLoggingTab = value == 4;
        IsGuestTab = value == 5;
        IsMiscTab = value == 6;
        IsDevTab = value == 7;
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

    partial void OnAccentColorChanged(Color value)
    {
        AccentHexInput = ToHex(value);
        ApplyTheme();
    }

    partial void OnBackgroundColorChanged(Color value)
    {
        BackgroundHexInput = ToHex(value);
        ApplyTheme();
    }

    partial void OnSoulTintChanged(Color value)
    {
        SoulHexInput = ToHex(value);
        ApplyTheme();
    }

    partial void OnSoulOpacityChanged(double value) => ApplyTheme();

    [RelayCommand]
    public void ApplyAccentHex() => ApplyHex(AccentHexInput, color => AccentColor = color, "акцентного цвета");

    [RelayCommand]
    public void ApplyBackgroundHex() => ApplyHex(BackgroundHexInput, color => BackgroundColor = color, "цвета фона");

    [RelayCommand]
    public void ApplySoulHex() => ApplyHex(SoulHexInput, color => SoulTint = color, "цвета свечения");

    private void ApplyHex(string input, Action<Color> apply, string label)
    {
        try
        {
            apply(Color.Parse(input.Trim()));
            HasError = false;
            StatusMessage = null;
        }
        catch
        {
            HasError = true;
            StatusMessage = $"Некорректный цвет для {label}. Пример: #7752B8.";
        }
    }

    [RelayCommand]
    public void SetParticleOrbs()
    {
        ParticleSettings.SetMode(ParticleSettings.Orbs);
        RefreshParticles();
    }

    [RelayCommand]
    public void SetParticleImages()
    {
        ParticleSettings.SetMode(ParticleSettings.Images);
        RefreshParticles();
    }

    [RelayCommand]
    public void ClearParticleImages()
    {
        ParticleAssets.Clear();
        ParticleAssets.NotifyChanged();
        RefreshParticles();
        ParticleStatusMessage = "Картинки удалены — снова шарики.";
    }

    [RelayCommand]
    public void RemoveParticleImage(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        ParticleAssets.RemoveImage(path);
        ParticleAssets.NotifyChanged();
        RefreshParticles();
        ParticleStatusMessage = "Картинка удалена.";
    }

    public void AddCroppedParticleImage(string sourcePath, Rect pixelRect)
    {
        try
        {
            ParticleAssets.AddImageWithCrop(sourcePath, pixelRect);
            ParticleAssets.NotifyChanged();
            RefreshParticles();
            ParticleStatusMessage = "Картинка добавлена с ручной обрезкой.";
        }
        catch (Exception ex)
        {
            ParticleStatusMessage = $"Не удалось добавить картинку: {ex.Message}";
        }
    }

    public void ApplyManualCrop(string processedPath, string sourcePath, Rect pixelRect)
    {
        try
        {
            ParticleAssets.SaveCrop(processedPath, sourcePath, pixelRect);
            ParticleAssets.NotifyChanged();
            RefreshParticles();
            ParticleStatusMessage = "Картинка обрезана вручную.";
        }
        catch (Exception ex)
        {
            ParticleStatusMessage = $"Не удалось обрезать картинку: {ex.Message}";
        }
    }

    public Task AddParticleImagesAsync(IReadOnlyList<string> paths)
    {
        var added = 0;
        var cropped = 0;
        string? firstError = null;

        // RenderTargetBitmap (circle crop) must run on the UI thread.
        foreach (var path in paths)
        {
            try
            {
                var result = ParticleAssets.AddImage(path);
                added++;
                if (result.Cropped)
                    cropped++;
            }
            catch (Exception ex)
            {
                firstError ??= ex.Message;
            }
        }

        ParticleAssets.NotifyChanged();
        RefreshParticles();
        ParticleStatusMessage = added switch
        {
            0 => $"Не удалось добавить картинки{(string.IsNullOrWhiteSpace(firstError) ? "." : $": {firstError}")}",
            _ when cropped == added => $"Добавлено картинок: {added}. Они автоматически обрезаны в круг.",
            _ when cropped == 0 => $"Добавлено картинок: {added} без обрезки в круг из-за ошибки обработки.",
            _ => $"Добавлено картинок: {added}, из них обрезано в круг: {cropped}.",
        };
        return Task.CompletedTask;
    }

    private void RefreshParticles()
    {
        ParticleImageCount = ParticleAssets.GetImages().Count;
        IsParticleOrbs = ParticleSettings.Mode == ParticleSettings.Orbs;
        IsParticleImages = ParticleSettings.Mode == ParticleSettings.Images;
        RebuildParticleItems();
    }

    private void RebuildParticleItems()
    {
        foreach (var item in ParticleImageItems)
            item.Image?.Dispose();

        var items = new ObservableCollection<ParticleImageItem>();
        foreach (var path in ParticleAssets.GetImages())
        {
            try
            {
                items.Add(new ParticleImageItem { Path = path, Image = new Bitmap(path) });
            }
            catch
            {
                // Skip unreadable previews.
            }
        }
        ParticleImageItems = items;
    }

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
        if (preset == null) return;
        AccentColor = Color.Parse(preset.AccentHex);
        BackgroundColor = Color.Parse(preset.BackgroundHex);
        SoulTint = Color.Parse(preset.SoulHex);
        SoulOpacity = preset.SoulOpacity;
        ThemeManager.SavePresetId(preset.Name);
    }

    [RelayCommand]
    public void ExportTheme()
    {
        try
        {
            Directory.CreateDirectory(LauncherPaths.DirThemes);
            var name = $"custom-{DateTime.Now:yyyyMMdd-HHmmss}.json";
            ThemeManager.ExportTheme(Path.Combine(LauncherPaths.DirThemes, name),
                new ThemePreset(name, ToHex(AccentColor), ToHex(BackgroundColor), ToHex(SoulTint), SoulOpacity));
            ThemeManager.LoadThemeFiles(LauncherPaths.DirThemes);
            HasError = false;
            StatusMessage = Loc.Current == Loc.English
                ? $"Theme exported to {name}"
                : $"Тема экспортирована в {name}";
            OnPropertyChanged(nameof(Presets));
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Export failed: {ex.Message}";
        }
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

    public sealed record AddonSectionItem(string Id, string Title);

    private void RefreshProtocolStatus()
    {
        if (!ProtocolHandlerService.IsSupported)
        {
            IsProtocolRegistered = false;
            ProtocolStatusText = "Доступно только на Windows.";
            return;
        }

        IsProtocolRegistered = ProtocolHandlerService.AreProtocolsRegistered();
        ProtocolStatusText = IsProtocolRegistered
            ? "Ссылки ss14:// и ss14s:// привязаны к этому лаунчеру"
            : "Протокол ss14:// не привязан к текущему exe";
    }

    [RelayCommand]
    public void RegisterProtocols()
    {
        var ok = ProtocolHandlerService.TryRegisterProtocols(out var message);
        HasError = !ok;
        StatusMessage = message;
        RefreshProtocolStatus();
    }

    [RelayCommand]
    public void OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Directory.CreateDirectory(path);
            ShellOpen.Open(path);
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

public sealed class ParticleImageItem
{
    public required string Path { get; init; }
    public Bitmap? Image { get; init; }
}
