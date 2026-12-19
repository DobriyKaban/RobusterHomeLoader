using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Services;
using Robuster.Core.Paths;
using Robuster.Core.Storage;
using Robuster.Modding;

namespace Robuster.App.ViewModels;

public partial class ResourcePackItemViewModel : ObservableObject
{
    [ObservableProperty] private string _id = "";
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string? _author;
    [ObservableProperty] private string? _version;
    [ObservableProperty] private string? _description;
    [ObservableProperty] private int _priority;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateDisplay))] private bool _isEnabled = true;
    [ObservableProperty] private string? _iconPath;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasIcon))] private Bitmap? _icon;
    [ObservableProperty] private int _position;
    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    public ResourcePack SourcePack { get; init; } = null!;
    public bool HasIcon => Icon != null;
    public bool HasMetadata => !string.IsNullOrWhiteSpace(Author) || !string.IsNullOrWhiteSpace(Version);
    public string MetadataDisplay => string.Join("  /  ", new[] { string.IsNullOrWhiteSpace(Author) ? null : $"Автор: {Author}", string.IsNullOrWhiteSpace(Version) ? null : $"v{Version}" }.Where(value => value != null));
    public string StateDisplay => IsEnabled ? "Включён" : "Отключён";
    public string DisplayDescription => string.IsNullOrWhiteSpace(Description) ? "Автор не добавил описание." : Description;

    partial void OnIsEnabledChanged(bool value)
    {
        if (SourcePack != null) SourcePack.IsEnabled = value;
    }

    partial void OnPriorityChanged(int value)
    {
        if (SourcePack != null) SourcePack.Priority = value;
    }
}

public partial class ResourcePacksViewModel : ViewModelBase
{
    private readonly ResourcePackManager _packManager;
    private readonly ConfigRepository? _config;
    private bool _suppressSave;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Summary))] private ObservableCollection<ResourcePackItemViewModel> _packs = [];
    [ObservableProperty] private string _packsDirectory = LauncherPaths.DirResourcePacks;
    public string Summary => Packs.Count == 0 ? "Ресурс-паки ещё не установлены" : $"Установлено: {Packs.Count}. Включено: {Packs.Count(pack => pack.IsEnabled)}.";

    public ResourcePacksViewModel(ResourcePackManager packManager, string? packsDirectory = null, ConfigRepository? config = null)
    {
        _packManager = packManager;
        _config = config;
        PacksDirectory = packsDirectory ?? LauncherPaths.DirResourcePacks;
        RefreshPacks();
    }

    [RelayCommand]
    public void RefreshPacks()
    {
        var previousStates = Packs.ToDictionary(pack => pack.Id, pack => (pack.IsEnabled, pack.Priority));
        _packManager.DiscoverResourcePacks(PacksDirectory);
        if (previousStates.Count == 0)
            ResourcePackStateStore.Apply(_packManager, _config);

        _suppressSave = true;
        try
        {
            var items = new List<ResourcePackItemViewModel>();
            foreach (var pack in _packManager.Packs)
            {
                var state = previousStates.Count > 0
                    ? previousStates.GetValueOrDefault(pack.Id, (pack.IsEnabled, pack.Priority))
                    : (pack.IsEnabled, pack.Priority);
                pack.IsEnabled = state.IsEnabled;
                pack.Priority = state.Priority;
                var item = new ResourcePackItemViewModel
                {
                    SourcePack = pack, Id = pack.Id, Name = pack.Name, Author = pack.Author, Version = pack.Version,
                    Description = pack.Description, Priority = state.Priority, IsEnabled = state.IsEnabled, IconPath = pack.IconPath
                };
                if (item.IconPath != null)
                {
                    try { using var stream = File.OpenRead(item.IconPath); item.Icon = Bitmap.DecodeToWidth(stream, 96); }
                    catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NullReferenceException) { item.Icon = null; }
                }
                item.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(ResourcePackItemViewModel.IsEnabled))
                    {
                        OnPropertyChanged(nameof(Summary));
                        SaveState();
                    }
                };
                items.Add(item);
            }
            foreach (var previous in Packs) previous.Icon?.Dispose();
            Packs = new ObservableCollection<ResourcePackItemViewModel>(items.OrderByDescending(pack => pack.Priority));
            UpdatePositions(persist: false);
        }
        finally
        {
            _suppressSave = false;
        }
    }

    private void UpdatePositions(bool persist = true)
    {
        for (var index = 0; index < Packs.Count; index++)
        {
            var pack = Packs[index];
            pack.Position = index + 1;
            pack.Priority = Packs.Count - index - 1;
            pack.CanMoveUp = index > 0;
            pack.CanMoveDown = index < Packs.Count - 1;
        }
        if (persist) SaveState();
    }

    private void SaveState()
    {
        if (_suppressSave || _config == null) return;
        ResourcePackStateStore.Save(Packs.Select(p => p.SourcePack), _config);
    }

    [RelayCommand]
    public void MoveUp(ResourcePackItemViewModel? item)
    {
        if (item == null) return;
        var index = Packs.IndexOf(item);
        if (index <= 0) return;
        Packs.Move(index, index - 1);
        UpdatePositions();
    }

    [RelayCommand]
    public void MoveDown(ResourcePackItemViewModel? item)
    {
        if (item == null) return;
        var index = Packs.IndexOf(item);
        if (index < 0 || index >= Packs.Count - 1) return;
        Packs.Move(index, index + 1);
        UpdatePositions();
    }

    [RelayCommand]
    public void OpenPacksFolder()
    {
        Directory.CreateDirectory(PacksDirectory);
        ShellOpen.Open(PacksDirectory);
    }
}
