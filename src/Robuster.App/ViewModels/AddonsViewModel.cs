using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Services;
using Robuster.Core.Paths;
using Robuster.Extensibility;

namespace Robuster.App.ViewModels;

public partial class AddonsViewModel : ViewModelBase, IDisposable
{
    private readonly AddonManager _addons;

    [ObservableProperty] private ObservableCollection<AddonItemViewModel> _items = [];
    [ObservableProperty] private ObservableCollection<string> _loadFailures = [];

    public string AddonsDirectory => LauncherPaths.DirAddons;

    public string Summary
    {
        get
        {
            var total = Items.Count;
            if (total == 0) return "Аддоны ещё не установлены";
            var running = Items.Count(item => item.IsInitialized);
            var failed = Items.Count(item => item.LoadError != null);
            return failed > 0
                ? $"Установлено: {total}. Работает: {running}. Ошибок: {failed}."
                : $"Установлено: {total}. Работает: {running}.";
        }
    }

    public AddonsViewModel(AddonManager addons)
    {
        _addons = addons;
        _addons.Changed += OnAddonsChanged;
        Refresh();
    }

    private void OnAddonsChanged() => Dispatcher.UIThread.Post(Refresh);

    public void Dispose() => _addons.Changed -= OnAddonsChanged;

    private void Refresh()
    {
        Items = new ObservableCollection<AddonItemViewModel>(
            _addons.States.Select(state => new AddonItemViewModel(state, SetAddonEnabledAsync)));
        LoadFailures = new ObservableCollection<string>(_addons.LoadFailures);
        OnPropertyChanged(nameof(Summary));
    }

    private Task SetAddonEnabledAsync(string id, bool enabled) => _addons.SetEnabledAsync(id, enabled);

    [RelayCommand]
    public async Task RescanAsync() => await _addons.RescanAsync(LauncherPaths.DirAddons);

    [RelayCommand]
    public void OpenFolder()
    {
        Directory.CreateDirectory(AddonsDirectory);
        ShellOpen.Open(AddonsDirectory);
    }
}

public partial class AddonItemViewModel : ObservableObject
{
    private readonly Func<string, bool, Task> _setEnabled;

    public string Id { get; init; }
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string SourceFile { get; init; } = "";
    public string? LoadError { get; init; }
    public bool IsInitialized { get; init; }
    public string ContributionsDisplay { get; init; } = "";

    [ObservableProperty] private bool _isEnabled;

    public string StateDisplay => LoadError != null ? "ОШИБКА" : IsEnabled ? "АКТИВЕН" : "ВЫКЛ";
    public string StatusLine => LoadError != null ? LoadError : IsEnabled ? "Работает без перезапуска лаунчера" : "Остановлен, его вкладки и темы скрыты";

    public AddonItemViewModel(AddonState state, Func<string, bool, Task> setEnabled)
    {
        _setEnabled = setEnabled;
        Id = state.Id;
        Name = state.Name;
        Version = state.Version;
        Author = state.Author;
        Description = state.Description;
        SourceFile = Path.GetFileName(state.DllPath);
        LoadError = state.LoadError;
        IsInitialized = state.IsInitialized;
        _isEnabled = state.IsEnabled;
        var parts = new List<string>();
        if (state.TabCount > 0) parts.Add($"вкладок: {state.TabCount}");
        if (state.ThemeCount > 0) parts.Add($"тем: {state.ThemeCount}");
        if (state.SectionCount > 0) parts.Add($"разделов настроек: {state.SectionCount}");
        if (state.CommandCount > 0) parts.Add($"команд: {state.CommandCount}");
        if (state.InterceptorCount > 0) parts.Add($"перехватчиков запуска: {state.InterceptorCount}");
        if (state.DecoratesPages) parts.Add("меняет компоновку страниц");
        ContributionsDisplay = parts.Count == 0 ? "Ничего не добавляет" : string.Join(" · ", parts);
    }

    [RelayCommand]
    public void ToggleEnabled() => IsEnabled = !IsEnabled;

    partial void OnIsEnabledChanged(bool value) => _ = _setEnabled(Id, value);
}
