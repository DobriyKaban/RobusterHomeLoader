using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO.Compression;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Services;
using Robuster.Core.Paths;
using Robuster.Core.Storage;
using Robuster.Modding;

namespace Robuster.App.ViewModels;

public partial class ModsViewModel : ViewModelBase
{
    private readonly ModManager _modManager;
    private readonly ConfigRepository? _config;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] private ObservableCollection<ModItemViewModel> _mods = [];
    [ObservableProperty] private ModItemViewModel? _selectedMod;
    [ObservableProperty] private string _modsDirectory = LauncherPaths.DirMods;
    [ObservableProperty] private string? _discoveryMessage;
    [ObservableProperty] private bool _hasDiscoveryIssues;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] private bool _hasConflicts;
    [ObservableProperty] private string? _conflictBanner;
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _hookSearchQuery = "";
    [ObservableProperty] private bool _isHooksExpanded = true;
    [ObservableProperty] private bool _showOnlyConflictingHooks;

    partial void OnShowOnlyConflictingHooksChanged(bool value)
    {
        OnPropertyChanged(nameof(FilteredSelectedHooks));
        OnPropertyChanged(nameof(HasFilteredHooks));
    }

    public string HooksChevron => IsHooksExpanded ? "down" : "right";

    partial void OnIsHooksExpandedChanged(bool value) => OnPropertyChanged(nameof(HooksChevron));

    [RelayCommand]
    public void ToggleHooks() => IsHooksExpanded = !IsHooksExpanded;

    [RelayCommand]
    public void ShowConflicts()
    {
        var conflicting = Mods.Where(m => m.HasConflicts).ToList();
        if (conflicting.Count == 0) return;
        var index = conflicting.IndexOf(SelectedMod!);
        SelectedMod = conflicting[(index + 1) % conflicting.Count];
    }

    public string Summary => Mods.Count == 0
        ? "Патчи ещё не установлены"
        : $"Всего: {Mods.Count}  |  Активно: {Mods.Count(mod => mod.IsEnabled)}{(HasConflicts ? "  |  ⚠️ Обнаружен конфликт хуков!" : "  |  ✓ Совместимы")}";

    partial void OnHookSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(FilteredSelectedHooks));
        OnPropertyChanged(nameof(HasFilteredHooks));
    }

    partial void OnSelectedModChanged(ModItemViewModel? oldValue, ModItemViewModel? newValue)
    {
        if (oldValue != null) oldValue.IsSelected = false;
        if (newValue != null) newValue.IsSelected = true;
        OnPropertyChanged(nameof(FilteredSelectedHooks));
        OnPropertyChanged(nameof(HasFilteredHooks));
    }

    public bool HasFilteredHooks => FilteredSelectedHooks.Any();

    public IEnumerable<HookDisplayItem> FilteredSelectedHooks
    {
        get
        {
            if (SelectedMod == null) return [];
            if (string.IsNullOrWhiteSpace(HookSearchQuery)) return FilterHooks(SelectedMod.DisplayHooks);
            var q = HookSearchQuery.Trim();
            return FilterHooks(SelectedMod.DisplayHooks.Where(h =>
                h.TargetType.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                h.TargetMethod.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                h.HookKind.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                h.PatchClass.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }
    }

    private IEnumerable<HookDisplayItem> FilterHooks(IEnumerable<HookDisplayItem> hooks) =>
        ShowOnlyConflictingHooks ? hooks.Where(h => h.IsConflicting) : hooks;

    public ModsViewModel(ModManager modManager, string? modsDirectory = null, ConfigRepository? config = null)
    {
        _modManager = modManager;
        _config = config;
        ModsDirectory = modsDirectory ?? LauncherPaths.DirMods;
        RefreshMods();
    }

    [RelayCommand]
    public void SelectMod(ModItemViewModel? mod)
    {
        if (mod != null) SelectedMod = mod;
    }

    [RelayCommand]
    public void RefreshMods()
    {
        var hasCurrentState = Mods.Count > 0;
        var previousStates = hasCurrentState
            ? Mods.GroupBy(mod => mod.Id).ToDictionary(group => group.Key, group => group.First().IsEnabled)
            : null;
        var savedStates = !hasCurrentState && _config != null ? ModEnabledState.Load(_config) : null;
        var previousSelectedId = SelectedMod?.Id;
        Directory.CreateDirectory(ModsDirectory);
        _modManager.DiscoverMods(ModsDirectory);
        HasDiscoveryIssues = _modManager.Issues.Count > 0;
        DiscoveryMessage = HasDiscoveryIssues
            ? string.Join(Environment.NewLine, _modManager.Issues.Select(issue => $"{Path.GetFileName(issue.AssemblyPath)}: {issue.Message}"))
            : null;

        var items = _modManager.Mods.Select(mod =>
        {
            var catalog = mod as CatalogMod;
            mod.IsEnabled = hasCurrentState
                ? previousStates!.GetValueOrDefault(mod.Id, false)
                : savedStates?.Contains(mod.Id) ?? (_config == null);
            var item = new ModItemViewModel
            {
                SourceMod = mod,
                Id = mod.Id,
                Name = mod.Name,
                Version = mod.Version,
                Description = mod.Description,
                IsEnabled = mod.IsEnabled,
                SourcePath = catalog?.AssemblyPath ?? "",
                Hooks = catalog?.Hooks ?? [],
                FileSizeDisplay = FormatSize(catalog?.AssemblyPath),
                FormatDisplay = FormatLabel(catalog?.Format)
            };
            item.OnStateChanged = () =>
            {
                OnPropertyChanged(nameof(Summary));
                RecomputeConflicts();
                PersistEnabledStates();
            };
            return item;
        }).ToList();

        Mods = new ObservableCollection<ModItemViewModel>(items);
        RecomputeConflicts();
        SelectedMod = items.FirstOrDefault(m => m.Id == previousSelectedId) ?? items.FirstOrDefault();
    }

    private static string FormatSize(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
        var bytes = new FileInfo(path).Length;
        return bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):F1} MB" : $"{Math.Max(1, bytes / 1024)} KB";
    }

    private static string FormatLabel(ModFormat? format) => format switch
    {
        ModFormat.Robuster or null => "Robuster",
        ModFormat.Marsey => "Marsey",
        ModFormat.Subverter => "Subverter",
        _ => "Harmony"
    };

    public void RecomputeConflicts()
    {
        var map = new Dictionary<string, List<ModItemViewModel>>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in Mods)
        {
            mod.HasConflicts = false;
            mod.ConflictSummary = "";
            mod.ConflictDetails.Clear();
            mod.ConflictingHookKeys.Clear();
        }

        foreach (var mod in Mods.Where(m => m.IsEnabled))
        {
            foreach (var hook in mod.Hooks)
            {
                if (IsVagueHook(hook)) continue;
                var key = $"{hook.TargetType}.{hook.TargetMethod}";
                var list = map.TryGetValue(key, out var existing) ? existing : map[key] = [];
                if (!list.Contains(mod)) list.Add(mod);
            }
        }

        var conflictMessages = new List<string>();
        foreach (var (target, list) in map)
        {
            if (list.Count <= 1) continue;

            var targetDisplay = ShortenTarget(target);
            var msg = $"Коллизия в {targetDisplay}: {string.Join(" и ", list.Select(m => $"«{m.Name}»"))}";
            if (!conflictMessages.Contains(msg)) conflictMessages.Add(msg);

            foreach (var mod in list)
            {
                mod.HasConflicts = true;
                mod.ConflictingHookKeys.Add(target);
                var others = string.Join(", ", list.Where(o => o != mod).Select(o => o.Name));
                var detail = $"{targetDisplay} — пересечение с {others}";
                if (!mod.ConflictDetails.Contains(detail)) mod.ConflictDetails.Add(detail);
                mod.ConflictSummary = $"Конфликт с {others} в {targetDisplay}";
            }
        }

        foreach (var mod in Mods)
            mod.NotifyHooksUpdated();

        HasConflicts = conflictMessages.Count > 0;
        ConflictBanner = HasConflicts ? string.Join(" • ", conflictMessages) : null;
        OnPropertyChanged(nameof(FilteredSelectedHooks));
    }

    private void PersistEnabledStates()
    {
        if (_config != null)
            ModEnabledState.Save(Mods.Select(mod => mod.SourceMod), _config);
    }

    private static bool IsVagueHook(ModHookInfo hook) =>
        string.IsNullOrEmpty(hook.TargetType) || hook.TargetType is "Engine" or "UnknownTarget" || hook.TargetMethod == "*";

    private static string ShortenTarget(string target)
    {
        var dot1 = target.LastIndexOf('.');
        if (dot1 <= 0) return target;
        var dot2 = target.LastIndexOf('.', dot1 - 1);
        return dot2 >= 0 ? target[(dot2 + 1)..] : target;
    }

    [RelayCommand]
    public void EnableAllMods()
    {
        foreach (var mod in Mods) mod.IsEnabled = true;
        OnPropertyChanged(nameof(Summary));
        RecomputeConflicts();
        PersistEnabledStates();
    }

    [RelayCommand]
    public void DisableAllMods()
    {
        foreach (var mod in Mods) mod.IsEnabled = false;
        OnPropertyChanged(nameof(Summary));
        RecomputeConflicts();
        PersistEnabledStates();
    }

    [RelayCommand]
    public void AutoResolveConflicts()
    {
        if (SelectedMod == null || !SelectedMod.HasConflicts) return;
        SelectedMod.IsEnabled = true;

        var myHookKeys = new HashSet<string>(SelectedMod.Hooks.Select(h => $"{h.TargetType}.{h.TargetMethod}"), StringComparer.OrdinalIgnoreCase);
        foreach (var other in Mods.Where(m => m != SelectedMod && m.IsEnabled))
        {
            if (other.Hooks.Any(h => myHookKeys.Contains($"{h.TargetType}.{h.TargetMethod}")))
                other.IsEnabled = false;
        }
        OnPropertyChanged(nameof(Summary));
        RecomputeConflicts();
        PersistEnabledStates();
    }

    [RelayCommand]
    public async Task CopyConflictsReportAsync()
    {
        if (SelectedMod == null) return;
        var text = SelectedMod.HasConflicts
            ? $"=== Отчет о коллизиях хуков: {SelectedMod.Name} (v{SelectedMod.Version}) ===\n" +
              string.Join("\n", SelectedMod.ConflictDetails.Select(c => $"• {c}"))
            : $"Патч «{SelectedMod.Name}» не имеет конфликтов с активными модулями.";
        await ClipboardHelper.SetTextAsync(text);
    }

    [RelayCommand]
    public async Task CopyAllHooksAsync()
    {
        if (SelectedMod == null) return;
        var lines = SelectedMod.Hooks.Select(h => $"[{h.HookKind}] {h.TargetType} -> {h.TargetMethod} ({h.PatchClass})");
        var text = $"=== Список хуков: {SelectedMod.Name} ({SelectedMod.Hooks.Count} точек перехвата) ===\n" + string.Join("\n", lines);
        await ClipboardHelper.SetTextAsync(text);
    }

    [RelayCommand]
    public async Task CopyModPathAsync()
    {
        if (SelectedMod == null || string.IsNullOrEmpty(SelectedMod.SourcePath)) return;
        await ClipboardHelper.SetTextAsync(SelectedMod.SourcePath);
    }

    [RelayCommand]
    public void ShowInFolder(ModItemViewModel? mod)
    {
        mod ??= SelectedMod;
        if (mod == null) return;
        try
        {
            if (File.Exists(mod.SourcePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{mod.SourcePath}\"",
                    UseShellExecute = true
                });
                return;
            }
        }
        catch { }
        OpenModsFolder();
    }

    [RelayCommand]
    public void DeleteMod(ModItemViewModel? mod)
    {
        mod ??= SelectedMod;
        if (mod == null) return;
        try
        {
            if (!string.IsNullOrEmpty(mod.SourcePath) && File.Exists(mod.SourcePath))
                File.Delete(mod.SourcePath);
            RefreshMods();
        }
        catch (Exception ex)
        {
            HasDiscoveryIssues = true;
            DiscoveryMessage = $"Не удалось удалить «{mod.Name}»: {ex.Message}";
        }
    }

    public int InstallDroppedFiles(IEnumerable<string> filePaths)
    {
        Directory.CreateDirectory(ModsDirectory);
        int installed = 0;
        foreach (var file in filePaths)
        {
            if (!File.Exists(file)) continue;
            var ext = Path.GetExtension(file);
            if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(file, Path.Combine(ModsDirectory, Path.GetFileName(file)), overwrite: true);
                installed++;
            }
            else if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ZipFile.ExtractToDirectory(file, ModsDirectory, overwriteFiles: true);
                installed++;
            }
        }
        if (installed > 0)
            RefreshMods();
        return installed;
    }

    [RelayCommand]
    public void OpenModsFolder()
    {
        Directory.CreateDirectory(ModsDirectory);
        Process.Start(new ProcessStartInfo { FileName = ModsDirectory, UseShellExecute = true });
    }
}
