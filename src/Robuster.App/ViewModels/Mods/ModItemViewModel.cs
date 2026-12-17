using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Modding;

namespace Robuster.App.ViewModels;

public partial class ModItemViewModel : ObservableObject
{
    [ObservableProperty] private string _id = "";
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _version = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayDescription))] private string _description = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateDisplay))] private bool _isEnabled = true;
    [ObservableProperty] private string _formatDisplay = "Harmony";
    [ObservableProperty] private string _sourcePath = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHooks)), NotifyPropertyChangedFor(nameof(HookCountDisplay))] 
    private IReadOnlyList<ModHookInfo> _hooks = [];
    [ObservableProperty] private bool _isInspectorExpanded;
    [ObservableProperty] private bool _hasConflicts;
    [ObservableProperty] private string _conflictSummary = "";
    [ObservableProperty] private ObservableCollection<string> _conflictDetails = [];
    [ObservableProperty] private HashSet<string> _conflictingHookKeys = [];
    [ObservableProperty] private string _fileSizeDisplay = "";
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(InjectButtonLabel))] private bool _isInjected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(InjectButtonLabel))] private bool _isInjecting;

    public IRobusterMod SourceMod { get; init; } = null!;
    public Action? OnStateChanged { get; set; }
    public string StateDisplay => IsEnabled ? "Вкл" : "Выкл";
    public bool IsSubverterMod => string.Equals(FormatDisplay, "Subverter", StringComparison.OrdinalIgnoreCase);
    public string InjectButtonLabel => IsInjecting ? "Инжект..." : IsInjected ? "Re-inject" : "Inject";
    public string DisplayDescription => string.IsNullOrWhiteSpace(Description) ? "Модуль готов к инжекции в клиент Robust." : Description;
    public bool HasHooks => Hooks.Count > 0;
    public string HookCountDisplay => $"{Hooks.Count} хук{(Hooks.Count == 1 ? "" : (Hooks.Count is >= 2 and <= 4 ? "а" : "ов"))}";

    public IReadOnlyList<HookDisplayItem> DisplayHooks =>
        Hooks.Select(h => new HookDisplayItem(h, ConflictingHookKeys.Contains($"{h.TargetType}.{h.TargetMethod}"))).ToList();

    public void NotifyHooksUpdated()
    {
        OnPropertyChanged(nameof(DisplayHooks));
    }

    [RelayCommand]
    public void ToggleEnabled() => IsEnabled = !IsEnabled;

    [RelayCommand]
    public void ToggleInspector() => IsInspectorExpanded = !IsInspectorExpanded;

    partial void OnIsEnabledChanged(bool value)
    {
        if (SourceMod != null) SourceMod.IsEnabled = value;
        OnStateChanged?.Invoke();
    }
}
