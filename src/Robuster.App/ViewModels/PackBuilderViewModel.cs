using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.PackBuilder;
using Robuster.Core.Paths;
using Robuster.Engine.Content;
using Robuster.Modding;

namespace Robuster.App.ViewModels;

public enum PackBuilderSourceKind
{
    CacheDb,
    Folder
}

public enum PackReplacementSourceMode
{
    Png,
    Game
}

public partial class PackStateItemViewModel : ObservableObject
{
    public RsiModel Rsi { get; }
    public RsiStateModel State { get; }
    private readonly string _sourceKey;

    [ObservableProperty] private IImage? _thumb;
    [ObservableProperty] private IImage? _strip;

    public string Title => State.Name;
    public string Info => $"{State.Directions} напр. × {State.Frames} кадр.";

    public PackStateItemViewModel(RsiModel rsi, RsiStateModel state, string sourceKey)
    {
        Rsi = rsi;
        State = state;
        _sourceKey = sourceKey;
    }

    public async Task LoadThumbAsync(int maxSize, bool includeAllDirections = false)
    {
        if (Thumb != null) return;
        var bytes = await PackSpriteService.GetStatePngCachedAsync(Rsi, State, maxSize, _sourceKey, includeAllDirections);
        if (bytes == null) return;
        try
        {
            var bmp = new Bitmap(new MemoryStream(bytes));
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Thumb ??= bmp;
            });
        }
        catch
        {
        }
    }

    public async Task EnsureStripAsync()
    {
        if (Strip != null) return;
        var bmp = await Task.Run(() => PackSpriteService.LoadFullStripBitmap(Rsi, State, _sourceKey));
        if (bmp == null) return;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            Strip ??= bmp;
        });
    }
}

public partial class PackRsiItemViewModel : ObservableObject
{
    private readonly string _sourceKey;
    private ObservableCollection<PackStateItemViewModel>? _states;

    public RsiModel Model { get; }
    public string Title => Model.Name;
    public string Path => Model.CanonicalPath;
    public string SizeInfo => $"{Model.Width}×{Model.Height} • {Model.States.Count} сост.";
    public ObservableCollection<PackStateItemViewModel> States =>
        _states ??= new ObservableCollection<PackStateItemViewModel>(
            Model.States.Select(s =>
                DefaultStateVM != null && s == DefaultStateVM.State
                    ? DefaultStateVM
                    : new PackStateItemViewModel(Model, s, _sourceKey)));
    public PackStateItemViewModel? DefaultStateVM { get; }

    public PackRsiItemViewModel(RsiModel model, string sourceKey)
    {
        _sourceKey = sourceKey;
        Model = model;
        var def = model.DefaultState;
        DefaultStateVM = def != null ? new PackStateItemViewModel(model, def, sourceKey) : null;
    }
}

public partial class PackEntityItemViewModel : ObservableObject
{
    private readonly string _sourceKey;
    public EntityModel Model { get; }
    public string Id => Model.Id;
    public string Display => string.IsNullOrWhiteSpace(Model.Name) ? Model.Id : Model.Name!;
    public string Subtitle => Model.Id;
    public PackRsiItemViewModel? RsiVM { get; }
    public PackStateItemViewModel? IconState { get; private set; }
    [ObservableProperty] private IImage? _thumb;

    public PackEntityItemViewModel(EntityModel model, string sourceKey, PackRsiItemViewModel? sharedRsi = null)
    {
        _sourceKey = sourceKey;
        Model = model;
        RsiVM = sharedRsi ?? (model.MainRsi != null ? new PackRsiItemViewModel(model.MainRsi, sourceKey) : null);
        ResolveIconState();
    }

    private void ResolveIconState()
    {
        if (RsiVM == null) return;
        var preferred = Model.MainState;
        if (preferred != null && !string.Equals(preferred, RsiVM.DefaultStateVM?.State.Name, StringComparison.OrdinalIgnoreCase))
        {
            var matched = RsiVM.Model.States.FirstOrDefault(s => string.Equals(s.Name, preferred, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
            {
                IconState = new PackStateItemViewModel(RsiVM.Model, matched, _sourceKey);
                return;
            }
        }
        IconState = RsiVM.DefaultStateVM;
    }

    public async Task LoadThumbAsync()
    {
        var state = IconState;
        if (state == null || Thumb != null) return;
        var bytes = await PackSpriteService.GetStatePngCachedAsync(state.Rsi, state.State, 64, _sourceKey);
        if (bytes == null) return;
        try
        {
            var bmp = new Bitmap(new MemoryStream(bytes));
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Thumb ??= bmp;
            });
        }
        catch
        {
        }
    }
}

public partial class PackDirectionItemViewModel : ObservableObject
{
    private readonly string _sourceKey;
    public PackStateItemViewModel StateVm { get; }
    public int Direction { get; }
    public string Label { get; }
    [ObservableProperty] private IImage? _thumb;

    public PackDirectionItemViewModel(PackStateItemViewModel stateVm, int direction, string sourceKey)
    {
        StateVm = stateVm;
        Direction = direction;
        Label = ReplacementDef.DirectionLabel(direction);
        _sourceKey = sourceKey;
    }

    public async Task LoadThumbAsync()
    {
        if (Thumb != null) return;
        var bytes = await PackSpriteService.GetStatePngCachedAsync(StateVm.Rsi, StateVm.State, 64, _sourceKey, false, Direction);
        if (bytes == null) return;
        try
        {
            var bmp = new Bitmap(new MemoryStream(bytes));
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Thumb ??= bmp;
            });
        }
        catch
        {
        }
    }
}

public partial class PackReplacementItemViewModel : ObservableObject
{
    public ReplacementDef Def { get; }
    public string Title { get; }
    public string Subtitle { get; }
    [ObservableProperty] private IImage? _originalThumb;
    [ObservableProperty] private IImage? _replacementThumb;

    public PackReplacementItemViewModel(ReplacementDef def)
    {
        Def = def;
        var dirText = def.TargetDirection is { } td ? $" ({ReplacementDef.DirectionLabel(td)})" : "";
        Title = def.TargetRsi.TrimEnd('/').Split('/')[^1] +
                (def.TargetState != null ? $" › {def.TargetState}{dirText}" : "");
        Subtitle = def.Kind switch
        {
            ReplacementKind.StatePng => def.TargetDirection.HasValue ? "PNG для направления" : "PNG файл",
            ReplacementKind.StateFromGame => def.TargetDirection.HasValue ? "Спрайт направления" : "Спрайт из игры",
            ReplacementKind.WholeRsiFromGame => "Весь RSI из игры",
            ReplacementKind.WholeRsiFromFolder => "Весь RSI из папки",
            _ => ""
        };
    }

    public async Task LoadThumbsAsync(PackGameIndex? index, string sourceKey)
    {
        if (index == null) return;

        if (OriginalThumb == null && index.RsiByCanonical.TryGetValue(Def.TargetRsi, out var orig))
        {
            var state = !string.IsNullOrEmpty(Def.TargetState)
                ? orig.States.FirstOrDefault(s => s.Name == Def.TargetState)
                : orig.DefaultState;
            if (state != null)
            {
                var origDir = Def.TargetDirection ?? 0;
                var includeAll = !Def.TargetDirection.HasValue && state.Directions > 1;
                var bytes = await PackSpriteService.GetStatePngCachedAsync(orig, state, 64, sourceKey, includeAll, origDir);
                if (bytes != null)
                    await SetThumbAsync(bytes, isOriginal: true);
            }
        }

        if (ReplacementThumb != null) return;

        try
        {
            if (Def.Kind == ReplacementKind.StatePng && Def.SourcePngPath is { Length: > 0 } pngPath && File.Exists(pngPath))
            {
                var bmp = await Task.Run(() => PackSpriteService.LoadScaledPreview(pngPath, 64));
                if (bmp != null)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        ReplacementThumb ??= bmp;
                    });
                }
            }
            else if (Def.Kind == ReplacementKind.StateFromGame &&
                     index.RsiByCanonical.TryGetValue(Def.SourceRsi ?? "", out var rsi) &&
                     rsi.States.FirstOrDefault(s => s.Name == Def.SourceState) is { } ss)
            {
                var srcDir = Def.SourceDirection ?? Def.TargetDirection ?? 0;
                var png = await Task.Run(() => PackSpriteService.LoadStatePng(rsi, ss, 0, srcDir, 64, sourceKey));
                if (png != null)
                    await SetThumbAsync(png, isOriginal: false);
            }
            else if (Def.Kind == ReplacementKind.WholeRsiFromGame &&
                     Def.SourceRsi != null && index.RsiByCanonical.TryGetValue(Def.SourceRsi, out var wRsi) &&
                     wRsi.DefaultState is { } ds)
            {
                var bytes = await PackSpriteService.GetStatePngCachedAsync(wRsi, ds, 64, sourceKey);
                if (bytes != null)
                    await SetThumbAsync(bytes, isOriginal: false);
            }
            else if (Def.Kind == ReplacementKind.WholeRsiFromFolder &&
                     Def.SourceFolder is { Length: > 0 } folder && Directory.Exists(folder))
            {
                var firstPng = Directory.GetFiles(folder, "*.png").FirstOrDefault();
                if (firstPng != null)
                {
                    var bmp = await Task.Run(() => PackSpriteService.LoadScaledPreview(firstPng, 64));
                    if (bmp != null)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            ReplacementThumb ??= bmp;
                        });
                    }
                }
            }
        }
        catch
        {
        }
    }

    private async Task SetThumbAsync(byte[] bytes, bool isOriginal)
    {
        try
        {
            var bmp = new Bitmap(new MemoryStream(bytes));
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (isOriginal) OriginalThumb ??= bmp;
                else ReplacementThumb ??= bmp;
            });
        }
        catch
        {
        }
    }
}

public partial class PackBuilderViewModel : ViewModelBase
{
    private readonly Action? _onPackInstalled;
    private CancellationTokenSource? _indexCts;
    private CancellationTokenSource? _filterCts;
    private CancellationTokenSource? _compileCts;
    private CancellationTokenSource? _dbLoadCts;
    private bool _initialized;
    private int _warming;

    private static string SettingsDir => Path.Combine(LauncherPaths.DirLocalData, "packbuilder");
    private static string SettingsFilePath => Path.Combine(SettingsDir, "settings.json");

    public PackGameIndex? Index { get; private set; }

    public ObservableCollection<ContentSourceItemViewModel> DbSources { get; } = [];
    public ObservableCollection<VersionItemViewModel> DbVersions { get; } = [];
    [ObservableProperty] private ObservableCollection<PackEntityItemViewModel> _entitiesView = [];
    [ObservableProperty] private ObservableCollection<PackRsiItemViewModel> _rsisView = [];
    [ObservableProperty] private ObservableCollection<PackRsiItemViewModel> _sourceRsiList = [];
    public ObservableCollection<PackStateItemViewModel> SourceStateList { get; } = [];
    public ObservableCollection<PackReplacementItemViewModel> Replacements { get; } = [];
    public ObservableCollection<string> LogLines { get; } = [];
    public ObservableCollection<PackStateItemViewModel> CurrentStates { get; } = [];
    public ObservableCollection<PackDirectionItemViewModel> SelectedStateDirections { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCacheSourceMode), nameof(IsFolderSourceMode), nameof(ActiveSourceDisplay))]
    private PackBuilderSourceKind _sourceKind = PackBuilderSourceKind.CacheDb;

    public bool IsCacheSourceMode
    {
        get => SourceKind == PackBuilderSourceKind.CacheDb;
        set
        {
            if (value) SourceKind = PackBuilderSourceKind.CacheDb;
        }
    }

    public bool IsFolderSourceMode
    {
        get => SourceKind == PackBuilderSourceKind.Folder;
        set
        {
            if (value) SourceKind = PackBuilderSourceKind.Folder;
        }
    }

    [ObservableProperty] private ContentSourceItemViewModel? _selectedDbSource;
    [ObservableProperty] private VersionItemViewModel? _selectedDbVersion;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ActiveSourceDisplay))] private string _gameRoot = "";
    [ObservableProperty] private bool _hasGame;
    [ObservableProperty] private bool _isIndexing;
    [ObservableProperty] private int _scanValue;
    [ObservableProperty] private int _scanMax = 1;
    [ObservableProperty] private int _scanPercent;
    [ObservableProperty] private string _scanLabel = "";
    [ObservableProperty] private string _indexSummary = "Выберите кэш сервера или папку игры";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAutoDirection), nameof(IsSouthDirection), nameof(IsNorthDirection), nameof(IsEastDirection), nameof(IsWestDirection))]
    private int _previewDirection = -1;

    public bool IsAutoDirection => PreviewDirection < 0;
    public bool IsSouthDirection => PreviewDirection == 0;
    public bool IsNorthDirection => PreviewDirection == 1;
    public bool IsEastDirection => PreviewDirection == 2;
    public bool IsWestDirection => PreviewDirection == 3;
    public bool HasMultipleDirections => SelectedState?.State.Directions > 1;

    [ObservableProperty] private bool _showEntitiesMode = true;
    [ObservableProperty] private string _entityQuery = "";
    [ObservableProperty] private string _rsiQuery = "";
    [ObservableProperty] private PackEntityItemViewModel? _selectedEntity;
    [ObservableProperty] private PackRsiItemViewModel? _selectedRsi;
    [ObservableProperty] private PackStateItemViewModel? _selectedState;

    [ObservableProperty] private string _packName = "RobusterPack";
    [ObservableProperty] private string _packAuthor = "Robuster User";
    [ObservableProperty] private string _packVersion = "1.0.0";
    [ObservableProperty] private string _packDescription = "Собрано в Robuster Pack Builder";
    [ObservableProperty] private string _target = "";
    [ObservableProperty] private string _iconPath = "";

    [ObservableProperty] private bool _replacementOpen;
    [ObservableProperty] private PackReplacementSourceMode _sourceMode = PackReplacementSourceMode.Png;

    public bool SourcePngMode
    {
        get => SourceMode == PackReplacementSourceMode.Png;
        set
        {
            SourceMode = value ? PackReplacementSourceMode.Png : PackReplacementSourceMode.Game;
            OnPropertyChanged(nameof(SourceGameMode));
        }
    }

    public bool SourceGameMode
    {
        get => SourceMode == PackReplacementSourceMode.Game;
        set
        {
            SourceMode = value ? PackReplacementSourceMode.Game : PackReplacementSourceMode.Png;
            OnPropertyChanged(nameof(SourcePngMode));
        }
    }

    public bool IsWholeRsiMode => _pendingKind is ReplacementKind.WholeRsiFromGame or ReplacementKind.WholeRsiFromFolder;
    public bool ShowPngPickerUi => !IsWholeRsiMode && SourcePngMode;
    public bool ShowFolderPickerUi => IsWholeRsiMode && SourcePngMode;
    public bool SourceFileUiVisible => SourcePngMode;

    [ObservableProperty] private string _sourceQuery = "";
    [ObservableProperty] private PackRsiItemViewModel? _selectedSourceRsi;
    [ObservableProperty] private PackStateItemViewModel? _selectedSourceState;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSourceDirAuto), nameof(IsSourceDirSouth), nameof(IsSourceDirNorth), nameof(IsSourceDirEast), nameof(IsSourceDirWest), nameof(SourcePreviewDirection))]
    private int _selectedSourceDirection = -1;
    public bool HasSourceMultipleDirections => SourceGameMode && !IsWholeRsiMode && SelectedSourceState?.State.Directions > 1;
    public bool IsSourceDirAuto => SelectedSourceDirection < 0;
    public bool IsSourceDirSouth => SelectedSourceDirection == 0;
    public bool IsSourceDirNorth => SelectedSourceDirection == 1;
    public bool IsSourceDirEast => SelectedSourceDirection == 2;
    public bool IsSourceDirWest => SelectedSourceDirection == 3;
    public int SourcePreviewDirection => SelectedSourceDirection;
    [ObservableProperty] private string _pngPath = "";
    [ObservableProperty] private Bitmap? _pngPreview;

    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private string _statusBanner = "";
    [ObservableProperty] private bool _statusIsError;

    private ReplacementKind _pendingKind;
    private PackRsiItemViewModel? _pendingTargetRsi;
    private PackStateItemViewModel? _pendingTargetState;
    private int? _pendingTargetDirection;
    private string? _pendingSourceFolder;

    public string ActiveSourceKey => SourceKind == PackBuilderSourceKind.CacheDb
        ? $"db:{SelectedDbSource?.Path}:{SelectedDbVersion?.Info.Id}"
        : $"dir:{GameRoot}";

    public string ActiveSourceDisplay => SourceKind == PackBuilderSourceKind.CacheDb
        ? (SelectedDbVersion != null ? $"{SelectedDbSource?.Title} • {SelectedDbVersion.Title}" : "Кэш игры (версия не выбрана)")
        : (string.IsNullOrWhiteSpace(GameRoot) ? "Папка игры не выбрана" : GameRoot);

    public string ReplacementTargetText =>
        (_pendingTargetRsi?.Model.CanonicalPath ?? "?") +
        (_pendingTargetState != null
            ? $"  [{_pendingTargetState.State.Name}{(_pendingTargetDirection is { } td ? $" • {ReplacementDef.DirectionLabel(td)}" : "")}]"
            : "  (весь RSI)");

    public string LogLinesText => string.Join(Environment.NewLine, LogLines);

    public PackBuilderViewModel(Action? onPackInstalled = null)
    {
        _onPackInstalled = onPackInstalled;
        var saved = LoadSettings();
        GameRoot = saved.GameRoot;
    }

    public void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        RefreshDbSources();
    }

    [RelayCommand]
    private void SetPreviewDirection(string? dir)
    {
        PreviewDirection = int.TryParse(dir, out var parsed) ? parsed : -1;
    }

    [RelayCommand]
    public void RefreshDbSources()
    {
        var discovered = ContentExplorer.DiscoverSources();
        DbSources.Clear();
        foreach (var s in discovered)
            DbSources.Add(new ContentSourceItemViewModel { Source = s });
        SelectedDbSource = DbSources.FirstOrDefault();
    }

    partial void OnSelectedDbSourceChanged(ContentSourceItemViewModel? value)
    {
        _ = LoadDbVersionsAsync(value);
    }

    private async Task LoadDbVersionsAsync(ContentSourceItemViewModel? source)
    {
        _dbLoadCts?.Cancel();
        _dbLoadCts = new CancellationTokenSource();
        var ct = _dbLoadCts.Token;

        DbVersions.Clear();
        SelectedDbVersion = null;
        if (source == null || !File.Exists(source.Path)) return;

        try
        {
            var explorer = new ContentExplorer(source.Path);
            var versions = await explorer.GetVersionsAsync(ct);
            if (ct.IsCancellationRequested || SourceKind != PackBuilderSourceKind.CacheDb) return;
            foreach (var v in versions)
                DbVersions.Add(new VersionItemViewModel { Info = v });
            SelectedDbVersion = DbVersions.FirstOrDefault(v => v.Info.FileCount > 10) ?? DbVersions.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportStatus($"Не удалось открыть базу контента: {ex.Message}", isError: true);
        }
    }

    partial void OnSelectedDbVersionChanged(VersionItemViewModel? value)
    {
        OnPropertyChanged(nameof(ActiveSourceDisplay));
        if (SourceKind == PackBuilderSourceKind.CacheDb && value != null)
            _ = RescanAsync();
    }

    partial void OnSourceKindChanged(PackBuilderSourceKind value)
    {
        if (value == PackBuilderSourceKind.Folder && !string.IsNullOrWhiteSpace(GameRoot) && Directory.Exists(GameRoot))
            _ = RescanAsync();
        else if (value == PackBuilderSourceKind.CacheDb)
        {
            if (DbSources.Count == 0) RefreshDbSources();
            else if (SelectedDbVersion != null) _ = RescanAsync();
        }
    }

    public async Task SetGameFolderAndScanAsync(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        _initialized = true;
        _dbLoadCts?.Cancel();
        GameRoot = folder;
        SourceKind = PackBuilderSourceKind.Folder;
        await RescanAsync();
    }

    [RelayCommand]
    public async Task RescanAsync()
    {
        _indexCts?.Cancel();
        _indexCts = new CancellationTokenSource();
        var ct = _indexCts.Token;

        IsIndexing = true;
        ScanValue = 0;
        ScanMax = 1;
        ScanPercent = 0;
        ScanLabel = "Подготовка индекса…";
        ClearStatus();

        try
        {
            var progress = new Progress<(int current, int total, string label)>(p =>
            {
                ScanMax = Math.Max(1, p.total);
                ScanValue = Math.Min(p.current, ScanMax);
                ScanPercent = (int)Math.Clamp(Math.Round(100.0 * ScanValue / ScanMax), 0, 100);
                var label = p.label;
                if (label.Length > 72) label = "..." + label[^68..];
                ScanLabel = label;
            });

            var indexer = new PackGameIndexer();
            PackGameIndex index;
            if (SourceKind == PackBuilderSourceKind.CacheDb)
            {
                if (SelectedDbSource == null || SelectedDbVersion == null || !File.Exists(SelectedDbSource.Path))
                {
                    ReportStatus("Нет выбранной версии контента в кэше лаунчера.", isError: true);
                    return;
                }
                var explorer = new ContentExplorer(SelectedDbSource.Path);
                index = await indexer.BuildFromContentDbAsync(explorer, SelectedDbVersion.Info.Id, ActiveSourceDisplay, progress, ct);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(GameRoot) || !Directory.Exists(GameRoot))
                {
                    ReportStatus("Укажите существующую папку игры.", isError: true);
                    return;
                }
                index = await indexer.BuildFromDirectoryAsync(GameRoot, progress, ct);
                var s = LoadSettings();
                s.GameRoot = GameRoot;
                SaveSettings(s);
            }

            ct.ThrowIfCancellationRequested();
            ScanLabel = "Формируем каталог спрайтов…";
            ScanPercent = 98;
            var key = ActiveSourceKey;
            var (entitiesList, rsisList) = await Task.Run(() => BuildCollections(index, key, ct), ct);

            ct.ThrowIfCancellationRequested();
            Index = index;
            PackCompiler.Index = index;
            HasGame = index.Rsis.Count > 0;
            IndexSummary = $"Индекс: {index.Rsis.Count} RSI • {index.EntityById.Count} сущностей";
            ScanPercent = 100;

            EntitiesView = new ObservableCollection<PackEntityItemViewModel>(entitiesList);
            RsisView = new ObservableCollection<PackRsiItemViewModel>(rsisList);
            if (EntitiesView.Count == 0 && RsisView.Count > 0)
                ShowEntitiesMode = false;

            SelectedEntity = EntitiesView.FirstOrDefault();
            if (SelectedEntity == null)
                SelectedRsi = RsisView.FirstOrDefault();

            LogLine($"Индекс готов: {index.Rsis.Count} RSI, {index.EntityById.Count} сущностей.");
            _ = Task.WhenAll(Replacements.Select(r => r.LoadThumbsAsync(Index, key)));
            WarmThumbs();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportStatus($"Ошибка индексации: {ex.Message}", isError: true);
        }
        finally
        {
            IsIndexing = false;
        }
    }

    private static (List<PackEntityItemViewModel> Entities, List<PackRsiItemViewModel> Rsis) BuildCollections(
        PackGameIndex index,
        string key,
        CancellationToken ct)
    {
        var rsiMap = new Dictionary<string, PackRsiItemViewModel>(index.Rsis.Count, StringComparer.OrdinalIgnoreCase);
        var rsis = new List<PackRsiItemViewModel>(index.Rsis.Count);
        foreach (var r in index.Rsis)
        {
            ct.ThrowIfCancellationRequested();
            var vm = new PackRsiItemViewModel(r, key);
            rsiMap[r.CanonicalPath] = vm;
            rsis.Add(vm);
        }

        var entities = index.Entities
            .Where(e => !e.Abstract)
            .OrderBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
            .Select(e =>
            {
                ct.ThrowIfCancellationRequested();
                PackRsiItemViewModel? shared = null;
                if (e.MainRsi != null)
                    rsiMap.TryGetValue(e.MainRsi.CanonicalPath, out shared);
                return new PackEntityItemViewModel(e, key, shared);
            })
            .ToList();

        return (entities, rsis);
    }

    partial void OnSelectedEntityChanged(PackEntityItemViewModel? value)
    {
        if (value == null) return;
        SelectedRsi = value.RsiVM ?? (value.Model.MainRsi != null ? new PackRsiItemViewModel(value.Model.MainRsi, ActiveSourceKey) : null);
        _ = value.LoadThumbAsync();
    }

    partial void OnSelectedRsiChanged(PackRsiItemViewModel? value)
    {
        CurrentStates.Clear();
        if (value == null) return;
        foreach (var s in value.States) CurrentStates.Add(s);
        SelectedState = value.DefaultStateVM ?? CurrentStates.FirstOrDefault();
        _ = LoadStateThumbsAsync(CurrentStates);
    }

    partial void OnSelectedStateChanged(PackStateItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasMultipleDirections));
        SelectedStateDirections.Clear();
        if (value == null) return;

        _ = value.EnsureStripAsync();
        if (value.State.Directions > 1)
        {
            var key = ActiveSourceKey;
            for (var d = 0; d < value.State.Directions; d++)
            {
                var item = new PackDirectionItemViewModel(value, d, key);
                SelectedStateDirections.Add(item);
                _ = item.LoadThumbAsync();
            }
        }
    }

    partial void OnEntityQueryChanged(string value) => DebounceApplyFilter();
    partial void OnRsiQueryChanged(string value) => DebounceApplyFilter();

    private void DebounceApplyFilter()
    {
        _filterCts?.Cancel();
        _filterCts = new CancellationTokenSource();
        var token = _filterCts.Token;
        var ent = EntityQuery.Trim();
        var rsi = RsiQuery.Trim();
        _ = Task.Run(async () =>
        {
            await Task.Delay(140, token);
            await ApplyFilterAsync(ent, rsi, token);
        }, token);
    }

    private async Task ApplyFilterAsync(string entityToken, string rsiToken, CancellationToken ct)
    {
        var index = Index;
        if (index == null) return;

        var key = ActiveSourceKey;
        var (entitiesList, rsisList) = await Task.Run(() =>
        {
            var entQuery = string.IsNullOrWhiteSpace(entityToken)
                ? index.Entities.Where(e => !e.Abstract)
                : index.Entities.Where(e => !e.Abstract &&
                                            (e.Id.Contains(entityToken, StringComparison.OrdinalIgnoreCase) ||
                                             (e.Name?.Contains(entityToken, StringComparison.OrdinalIgnoreCase) ?? false)));

            var eList = entQuery.OrderBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                .Select(e =>
                {
                    ct.ThrowIfCancellationRequested();
                    return new PackEntityItemViewModel(e, key);
                })
                .ToList();

            var rsiQuery = string.IsNullOrWhiteSpace(rsiToken)
                ? index.Rsis
                : index.Rsis.Where(r => r.CanonicalPath.Contains(rsiToken, StringComparison.OrdinalIgnoreCase));

            var rList = rsiQuery.Select(r =>
            {
                ct.ThrowIfCancellationRequested();
                return new PackRsiItemViewModel(r, key);
            }).ToList();

            return (eList, rList);
        }, ct);

        if (ct.IsCancellationRequested) return;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested) return;
            EntitiesView = new ObservableCollection<PackEntityItemViewModel>(entitiesList);
            RsisView = new ObservableCollection<PackRsiItemViewModel>(rsisList);
            WarmThumbs();
        });
    }

    private async Task LoadStateThumbsAsync(ObservableCollection<PackStateItemViewModel> states)
    {
        foreach (var s in states.ToList())
            await s.LoadThumbAsync(160, includeAllDirections: true);
    }

    private void WarmThumbs()
    {
        var snapshotEnt = EntitiesView.Take(60).ToList();
        var snapshotRsi = RsisView.Take(60).ToList();
        _ = Task.Run(async () =>
        {
            if (Interlocked.Exchange(ref _warming, 1) == 1) return;
            try
            {
                foreach (var vm in snapshotEnt)
                    await vm.LoadThumbAsync();
                foreach (var r in snapshotRsi)
                {
                    if (r.DefaultStateVM != null)
                        await r.DefaultStateVM.LoadThumbAsync(44);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _warming, 0);
            }
        });
    }

    [RelayCommand]
    private void SelectState(PackStateItemViewModel? state) => SelectedState = state;

    [RelayCommand]
    private void ShowEntitiesTab() => ShowEntitiesMode = true;

    [RelayCommand]
    private void ShowRsisTab() => ShowEntitiesMode = false;

    [RelayCommand]
    private void StartReplaceState(PackStateItemViewModel? state)
    {
        if (state == null) return;
        OpenStateReplacementModal(state, targetDirection: null);
    }

    [RelayCommand]
    private void StartReplaceDirection(PackDirectionItemViewModel? dir)
    {
        if (dir == null) return;
        OpenStateReplacementModal(dir.StateVm, dir.Direction);
    }

    private void OpenStateReplacementModal(PackStateItemViewModel state, int? targetDirection)
    {
        _pendingKind = ReplacementKind.StatePng;
        _pendingTargetState = state;
        _pendingTargetDirection = targetDirection;
        _pendingTargetRsi = RsisView.FirstOrDefault(r =>
            r.Model.CanonicalPath.Equals(state.Rsi.CanonicalPath, StringComparison.OrdinalIgnoreCase))
            ?? new PackRsiItemViewModel(state.Rsi, ActiveSourceKey);

        SelectedSourceRsi = null;
        SelectedSourceState = null;
        SelectedSourceDirection = -1;
        PngPath = "";
        PngPreview = null;
        _pendingSourceFolder = null;
        SourceMode = PackReplacementSourceMode.Png;
        SourceQuery = "";
        FilterSourceList("");

        ReplacementOpen = true;
        NotifyReplacementProps();
    }

    [RelayCommand]
    private void SetSourceDirection(string? dir)
    {
        SelectedSourceDirection = int.TryParse(dir, out var parsed) ? parsed : -1;
    }

    [RelayCommand]
    private void StartReplaceWholeRsi(PackRsiItemViewModel? rsi)
    {
        var target = rsi ?? SelectedRsi;
        if (target == null) return;
        _pendingKind = ReplacementKind.WholeRsiFromGame;
        _pendingTargetState = null;
        _pendingTargetDirection = null;
        _pendingTargetRsi = target;

        SelectedSourceRsi = null;
        SelectedSourceState = null;
        SelectedSourceDirection = -1;
        PngPath = "";
        PngPreview = null;
        _pendingSourceFolder = null;
        SourceMode = PackReplacementSourceMode.Game;
        SourceQuery = "";
        FilterSourceList("");

        ReplacementOpen = true;
        NotifyReplacementProps();
    }

    [RelayCommand]
    private void SetReplacePngSource() => SourceMode = PackReplacementSourceMode.Png;

    [RelayCommand]
    private void SetReplaceGameSource() => SourceMode = PackReplacementSourceMode.Game;

    partial void OnSourceQueryChanged(string value) => FilterSourceList(value);

    partial void OnSourceModeChanged(PackReplacementSourceMode value)
    {
        NotifyReplacementProps();
        if (value == PackReplacementSourceMode.Game) FilterSourceList(SourceQuery);
    }

    private void NotifyReplacementProps()
    {
        OnPropertyChanged(nameof(SourcePngMode));
        OnPropertyChanged(nameof(SourceGameMode));
        OnPropertyChanged(nameof(IsWholeRsiMode));
        OnPropertyChanged(nameof(ShowPngPickerUi));
        OnPropertyChanged(nameof(ShowFolderPickerUi));
        OnPropertyChanged(nameof(SourceFileUiVisible));
        OnPropertyChanged(nameof(HasSourceMultipleDirections));
        OnPropertyChanged(nameof(ReplacementTargetText));
    }

    private void FilterSourceList(string value)
    {
        var index = Index;
        if (index == null) return;

        var key = ActiveSourceKey;
        var q = value.Trim();

        var list = string.IsNullOrWhiteSpace(q)
            ? index.Rsis
            : index.Rsis.Where(r => r.CanonicalPath.Contains(q, StringComparison.OrdinalIgnoreCase));

        SourceRsiList = new ObservableCollection<PackRsiItemViewModel>(
            list.Select(r => new PackRsiItemViewModel(r, key)));
        _ = WarmSourceRsiThumbsAsync();
    }

    private async Task WarmSourceRsiThumbsAsync()
    {
        foreach (var r in SourceRsiList.Take(40).ToList())
        {
            if (r.DefaultStateVM != null)
                await r.DefaultStateVM.LoadThumbAsync(44);
        }
    }

    partial void OnSelectedSourceRsiChanged(PackRsiItemViewModel? value)
    {
        SourceStateList.Clear();
        SelectedSourceState = null;
        if (value == null) return;
        foreach (var s in value.States) SourceStateList.Add(s);
        SelectedSourceState = value.DefaultStateVM;
        _ = Task.Run(async () =>
        {
            foreach (var s in SourceStateList.ToList())
                await s.LoadThumbAsync(96);
        });
    }

    partial void OnSelectedSourceStateChanged(PackStateItemViewModel? value)
    {
        SelectedSourceDirection = -1;
        OnPropertyChanged(nameof(HasSourceMultipleDirections));
        _ = value?.EnsureStripAsync();
    }

    public void SetReplacementPngFile(string file)
    {
        PngPath = file;
        PngPreview = PackSpriteService.LoadScaledPreview(file, 160);
        if (PngPreview == null)
            ReportStatus("Не удалось прочитать выбранный PNG.", isError: true);
    }

    public void SetReplacementSourceFolder(string folder)
    {
        _pendingSourceFolder = folder;
        PngPath = folder;
        var firstPng = Directory.GetFiles(folder, "*.png").FirstOrDefault();
        PngPreview = firstPng != null ? PackSpriteService.LoadScaledPreview(firstPng, 160) : null;
        if (firstPng == null)
            ReportStatus("В выбранной папке не найдено PNG-файлов.", isError: true);
    }

    [RelayCommand]
    private void CancelReplacement() => ReplacementOpen = false;

    [RelayCommand]
    private void ConfirmReplacement()
    {
        var targetRsi = _pendingTargetRsi?.Model.CanonicalPath ?? "";
        var targetState = _pendingTargetState?.State.Name;

        ReplacementDef def;
        if (_pendingKind is ReplacementKind.WholeRsiFromGame or ReplacementKind.WholeRsiFromFolder)
        {
            if (SourceMode == PackReplacementSourceMode.Game)
            {
                if (SelectedSourceRsi == null)
                {
                    ReportStatus("Выберите исходный RSI.", isError: true);
                    return;
                }
                def = new ReplacementDef
                {
                    Kind = ReplacementKind.WholeRsiFromGame,
                    TargetRsi = targetRsi,
                    TargetState = targetState,
                    SourceRsi = SelectedSourceRsi.Model.CanonicalPath
                };
            }
            else
            {
                if (string.IsNullOrWhiteSpace(_pendingSourceFolder) || !Directory.Exists(_pendingSourceFolder))
                {
                    ReportStatus("Выберите папку с RSI (png + meta.json).", isError: true);
                    return;
                }
                def = new ReplacementDef
                {
                    Kind = ReplacementKind.WholeRsiFromFolder,
                    TargetRsi = targetRsi,
                    TargetState = targetState,
                    SourceFolder = _pendingSourceFolder
                };
            }
        }
        else
        {
            if (SourceMode == PackReplacementSourceMode.Png)
            {
                if (string.IsNullOrWhiteSpace(PngPath) || !File.Exists(PngPath))
                {
                    ReportStatus("Выберите PNG-файл.", isError: true);
                    return;
                }
                def = new ReplacementDef
                {
                    Kind = ReplacementKind.StatePng,
                    TargetRsi = targetRsi,
                    TargetState = targetState,
                    TargetDirection = _pendingTargetDirection,
                    SourcePngPath = PngPath
                };
            }
            else
            {
                if (SelectedSourceRsi == null || SelectedSourceState == null)
                {
                    ReportStatus("Выберите исходный RSI и состояние.", isError: true);
                    return;
                }
                def = new ReplacementDef
                {
                    Kind = ReplacementKind.StateFromGame,
                    TargetRsi = targetRsi,
                    TargetState = targetState,
                    TargetDirection = _pendingTargetDirection,
                    SourceRsi = SelectedSourceRsi.Model.CanonicalPath,
                    SourceState = SelectedSourceState.State.Name,
                    SourceDirection = SelectedSourceDirection >= 0 ? SelectedSourceDirection : null
                };
            }
        }

        var existing = Replacements.FirstOrDefault(r =>
            string.Equals(r.Def.TargetRsi, def.TargetRsi, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.Def.TargetState, def.TargetState, StringComparison.OrdinalIgnoreCase) &&
            r.Def.TargetDirection == def.TargetDirection);
        if (existing != null) Replacements.Remove(existing);

        var vm = new PackReplacementItemViewModel(def);
        Replacements.Add(vm);
        LogLine("+ " + def.Describe());
        _ = vm.LoadThumbsAsync(Index, ActiveSourceKey);
        ReplacementOpen = false;
    }

    [RelayCommand]
    private void RemoveReplacement(PackReplacementItemViewModel? vm)
    {
        if (vm == null) return;
        Replacements.Remove(vm);
        LogLine("− " + vm.Def.Describe());
    }

    [RelayCommand]
    private void ClearIcon() => IconPath = "";

    [RelayCommand]
    private void ClearLog()
    {
        LogLines.Clear();
        OnPropertyChanged(nameof(LogLinesText));
    }

    [RelayCommand]
    private void CancelWork() => _compileCts?.Cancel();

    public void SaveProjectTo(string filePath)
    {
        var project = new PackProject
        {
            Name = PackName,
            Description = PackDescription,
            Author = PackAuthor,
            Version = PackVersion,
            Target = Target,
            IconPngPath = IconPath.Length > 0 ? IconPath : null,
            GameRoot = GameRoot,
            Replacements = Replacements.Select(r => r.Def).ToList()
        };

        File.WriteAllText(filePath, JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true }));
        ReportStatus("Проект сохранён: " + Path.GetFileName(filePath), isError: false);
        LogLine("Проект сохранён: " + filePath);
    }

    public async Task LoadProjectFromAsync(string filePath)
    {
        try
        {
            var project = JsonSerializer.Deserialize<PackProject>(await File.ReadAllTextAsync(filePath));
            if (project == null) return;

            PackName = string.IsNullOrWhiteSpace(project.Name) ? "RobusterPack" : project.Name;
            PackDescription = project.Description ?? "";
            PackAuthor = string.IsNullOrWhiteSpace(project.Author) ? "Robuster User" : project.Author;
            PackVersion = string.IsNullOrWhiteSpace(project.Version) ? "1.0.0" : project.Version;
            Target = project.Target ?? "";
            IconPath = project.IconPngPath ?? "";

            Replacements.Clear();
            foreach (var def in project.Replacements)
                Replacements.Add(new PackReplacementItemViewModel(def));

            if (!string.IsNullOrWhiteSpace(project.GameRoot) && Directory.Exists(project.GameRoot))
            {
                GameRoot = project.GameRoot;
                SourceKind = PackBuilderSourceKind.Folder;
                await RescanAsync();
            }
            else if (Index != null)
            {
                _ = Task.WhenAll(Replacements.Select(r => r.LoadThumbsAsync(Index, ActiveSourceKey)));
            }

            ReportStatus("Проект загружен: " + Path.GetFileName(filePath), isError: false);
            LogLine("Проект загружен: " + filePath);
        }
        catch (Exception ex)
        {
            ReportStatus("Не удалось открыть проект: " + ex.Message, isError: true);
        }
    }

    [RelayCommand]
    public async Task InstallToLauncherAsync()
    {
        Directory.CreateDirectory(LauncherPaths.DirResourcePacks);
        await ExportFolderToAsync(LauncherPaths.DirResourcePacks, notifyLauncher: true);
    }

    public async Task CompileZipToAsync(string filePath)
    {
        if (!ValidateBeforeCompile()) return;

        RememberOutputDir(Path.GetDirectoryName(filePath));
        _compileCts?.Cancel();
        _compileCts = new CancellationTokenSource();
        IsWorking = true;
        LogLine("Сборка ZIP ресурс-пака...");

        try
        {
            var request = BuildCompileRequest();
            var progress = new Progress<string>(LogLine);
            var result = await PackCompiler.CompileZipAsync(request, filePath, progress, _compileCts.Token);
            HandleCompileResult(result, notifyLauncher: false);
        }
        finally
        {
            IsWorking = false;
        }
    }

    public async Task ExportFolderToAsync(string folderPath, bool notifyLauncher = false)
    {
        if (!ValidateBeforeCompile()) return;

        if (!notifyLauncher)
            RememberOutputDir(folderPath);

        _compileCts?.Cancel();
        _compileCts = new CancellationTokenSource();
        IsWorking = true;
        LogLine(notifyLauncher ? "Установка ресурс-пака в лаунчер..." : "Экспорт пака в папку...");

        try
        {
            var request = BuildCompileRequest();
            var progress = new Progress<string>(LogLine);
            var result = await PackCompiler.ExportFolderAsync(request, folderPath, progress, _compileCts.Token);
            HandleCompileResult(result, notifyLauncher);
        }
        finally
        {
            IsWorking = false;
        }
    }

    private bool ValidateBeforeCompile()
    {
        if (Index == null)
        {
            ReportStatus("Сначала выберите источник и дождитесь индексации.", isError: true);
            return false;
        }
        if (Replacements.Count == 0)
        {
            ReportStatus("Список замен пуст — добавьте хотя бы одну замену.", isError: true);
            return false;
        }
        return true;
    }

    private CompileRequest BuildCompileRequest() => new(
        PackName,
        PackAuthor,
        PackVersion,
        PackDescription,
        Target,
        string.IsNullOrWhiteSpace(IconPath) ? null : IconPath,
        Replacements.Select(r => r.Def).ToList());

    private void HandleCompileResult(CompileResult result, bool notifyLauncher)
    {
        if (result.Success)
        {
            if (notifyLauncher)
            {
                _onPackInstalled?.Invoke();
                ReportStatus($"Ресурс-пак установлен в лаунчер: {Path.GetFileName(result.OutputPath)}", isError: false);
            }
            else
            {
                ReportStatus($"Готово: {Path.GetFileName(result.OutputPath)}", isError: false);
            }
            return;
        }

        foreach (var err in result.Errors)
            LogLine("! " + err);
        ReportStatus(result.Errors.FirstOrDefault() ?? "Сборка завершилась с ошибкой.", isError: true);
    }

    public string SuggestZipFileName() =>
        PackCompiler.SanitizeFolderName(string.IsNullOrWhiteSpace(PackName) ? "RobusterPack" : PackName) + ".zip";

    public string SuggestProjectFileName() =>
        PackCompiler.SanitizeFolderName(string.IsNullOrWhiteSpace(PackName) ? "RobusterPack" : PackName) + ".rpack";

    public string GetRememberedOutputDirectory()
    {
        var dir = LoadSettings().OutputDir;
        return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : LauncherPaths.DirResourcePacks;
    }

    private void RememberOutputDir(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        var s = LoadSettings();
        s.OutputDir = dir;
        SaveSettings(s);
    }

    private void LogLine(string text)
    {
        void Append()
        {
            while (LogLines.Count > 300) LogLines.RemoveAt(0);
            LogLines.Add($"[{DateTime.Now:HH:mm:ss}] {text}");
            OnPropertyChanged(nameof(LogLinesText));
        }

        if (Dispatcher.UIThread.CheckAccess()) Append();
        else Dispatcher.UIThread.Post(Append);
    }

    private void ReportStatus(string message, bool isError)
    {
        StatusIsError = isError;
        StatusBanner = message;
        if (isError) LogLine("! " + message);
    }

    private void ClearStatus()
    {
        StatusBanner = "";
        StatusIsError = false;
    }

    private static PackBuilderSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var loaded = JsonSerializer.Deserialize<PackBuilderSettings>(File.ReadAllText(SettingsFilePath));
                if (loaded != null) return loaded;
            }
        }
        catch
        {
        }
        return new PackBuilderSettings();
    }

    private static void SaveSettings(PackBuilderSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
        }
    }
}

