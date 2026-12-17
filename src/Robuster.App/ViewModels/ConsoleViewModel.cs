using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Logging;
using Robuster.App.Services;
using Robuster.Core.Paths;
using Robuster.Core.Proxy;
using Robuster.Extensibility;
using Robuster.Modding;

namespace Robuster.App.ViewModels;

public partial class ConsoleViewModel : ViewModelBase, IDisposable
{
    private readonly ProxySettingsService _proxySettings;
    private readonly ModManager _modManager;
    private readonly AddonManager _addonManager;
    private readonly Func<bool> _isBusy;
    private readonly Func<int> _runningGames;
    private readonly List<LauncherLogEntry> _allLogs = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAllFilter), nameof(IsInfoFilter), nameof(IsWarnFilter), nameof(IsDebugFilter))]
    private string _selectedFilter = "all";
    [ObservableProperty] private bool _onlyErrors;
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private ObservableCollection<LauncherLogEntry> _visibleLogs = [];
    [ObservableProperty] private bool _showCopyConfirmation;

    public bool IsAllFilter => SelectedFilter == "all";
    public bool IsInfoFilter => SelectedFilter == "info";
    public bool IsWarnFilter => SelectedFilter == "warn";
    public bool IsDebugFilter => SelectedFilter == "debug";
    public bool HasLogs => VisibleLogs.Count > 0;
    public string LogCountLabel => $"{VisibleLogs.Count} строк";
    public bool IsGameRunning => _runningGames() > 0;
    public bool IsBusy => _isBusy();
    public string ProxySummary => _proxySettings.Current.Enabled
        ? $"{_proxySettings.Current.Kind} {_proxySettings.Current.Host}:{_proxySettings.Current.Port}"
        : "Напрямую";
    public int ActiveModCount => _modManager.Mods.Count(m => m.IsEnabled);
    public int ActiveAddonCount => _addonManager.Addons.Count;

    public ConsoleViewModel(
        ProxySettingsService proxySettings,
        ModManager modManager,
        AddonManager addonManager,
        Func<bool> isBusy,
        Func<int> runningGames)
    {
        _proxySettings = proxySettings;
        _modManager = modManager;
        _addonManager = addonManager;
        _isBusy = isBusy;
        _runningGames = runningGames;

        _allLogs.AddRange(LauncherLogFeed.Snapshot());
        RefreshVisible();

        LauncherLogFeed.EntryAdded += OnEntryAdded;
        LauncherLogFeed.Cleared += OnFeedCleared;
    }

    public void RefreshRuntimeStats()
    {
        OnPropertyChanged(nameof(IsGameRunning));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(ProxySummary));
        OnPropertyChanged(nameof(ActiveModCount));
        OnPropertyChanged(nameof(ActiveAddonCount));
    }

    partial void OnOnlyErrorsChanged(bool value) => RefreshVisible();
    partial void OnSearchQueryChanged(string value) => RefreshVisible();

    [RelayCommand]
    public void SetFilter(string? filter)
    {
        SelectedFilter = string.IsNullOrWhiteSpace(filter) ? "all" : filter;
        RefreshVisible();
    }

    [RelayCommand]
    public void ClearLogs()
    {
        LauncherLogFeed.Clear();
    }

    [RelayCommand]
    public void OpenLogsFolder()
    {
        Directory.CreateDirectory(LauncherPaths.DirLogs);
        ShellOpen.Open(LauncherPaths.DirLogs);
    }

    [RelayCommand]
    public async Task CopyLogsAsync()
    {
        if (VisibleLogs.Count == 0) return;
        var text = string.Join(Environment.NewLine,
            VisibleLogs.Select(line => $"[{line.TimeLabel}] [{line.StreamLabel}] [{line.Source}] {line.Message}"));
        if (await ClipboardHelper.SetTextAsync(text))
        {
            ShowCopyConfirmation = true;
            await Task.Delay(1600);
            Dispatcher.UIThread.Post(() => ShowCopyConfirmation = false);
        }
    }

    private void OnEntryAdded(LauncherLogEntry entry)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _allLogs.Add(entry);
            if (_allLogs.Count > 500) _allLogs.RemoveAt(0);
            if (Matches(entry))
            {
                VisibleLogs.Add(entry);
                OnPropertyChanged(nameof(HasLogs));
                OnPropertyChanged(nameof(LogCountLabel));
            }
        });
    }

    private void OnFeedCleared()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _allLogs.Clear();
            VisibleLogs.Clear();
            OnPropertyChanged(nameof(HasLogs));
            OnPropertyChanged(nameof(LogCountLabel));
        });
    }

    private void RefreshVisible()
    {
        VisibleLogs = new ObservableCollection<LauncherLogEntry>(_allLogs.Where(Matches));
        OnPropertyChanged(nameof(HasLogs));
        OnPropertyChanged(nameof(LogCountLabel));
    }

    private bool Matches(LauncherLogEntry entry)
    {
        if (OnlyErrors && !entry.IsError) return false;
        if (SelectedFilter == "info" && (entry.IsError || entry.IsDebug)) return false;
        if (SelectedFilter == "warn" && !entry.IsError) return false;
        if (SelectedFilter == "debug" && !entry.IsDebug) return false;
        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var q = SearchQuery.Trim();
            if (!entry.Message.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !entry.Source.Contains(q, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    public void Dispose()
    {
        LauncherLogFeed.EntryAdded -= OnEntryAdded;
        LauncherLogFeed.Cleared -= OnFeedCleared;
    }
}

