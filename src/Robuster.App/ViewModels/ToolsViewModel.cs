using System.Collections.ObjectModel;
using System.Reflection.Metadata;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.App.Services;
using Robuster.Core.Auth;
using Robuster.Core.Proxy;
using Robuster.Core.Storage;
using Robuster.Engine.Content;
using Serilog;

namespace Robuster.App.ViewModels;

public sealed record ToolInfo(string Id, string Title, string Description, string IconKind);

public sealed record BreadcrumbSegment(string Label, string Prefix);

public partial class RsiStateViewModel : ObservableObject
{
    public required string Name { get; init; }
    public required Avalonia.Media.Imaging.Bitmap[] Frames { get; init; }
    public required double[] DelaysMs { get; init; }
    public required int FrameWidth { get; init; }
    public required int FrameHeight { get; init; }
    [ObservableProperty] private int _frameIndex;
    public Avalonia.Media.Imaging.Bitmap CurrentFrame => Frames[Math.Clamp(FrameIndex, 0, Frames.Length - 1)];
    public string FrameLabel => $"{FrameIndex + 1}/{Frames.Length}";
}

public partial class DiffEntryViewModel : ObservableObject
{
    public required Robuster.Engine.Content.ContentDiffKind Kind { get; init; }
    public required string Path { get; init; }
    public required string SizeDisplay { get; init; }
    public string KindLabel => Kind switch
    {
        Robuster.Engine.Content.ContentDiffKind.Added => "+",
        Robuster.Engine.Content.ContentDiffKind.Removed => "-",
        _ => "~"
    };
}

public partial class PrototypeMatchViewModel : ObservableObject
{
    public required string Path { get; init; }
    public required string Snippet { get; init; }
    public required string MatchedLine { get; init; }
}

public sealed record LintReportEntry(string ModName, string Hook, string Target, bool Found);

public partial class ContentSourceItemViewModel : ObservableObject
{
    public required ContentDatabaseSource Source { get; init; }
    public string Title => Source.Title;
    public string Path => Source.Path;
    public string SizeDisplay => TimeFormat.SizeLabel(Source.SizeBytes);
    [ObservableProperty] private bool _isSelected;
}

public partial class VersionItemViewModel : ObservableObject
{
    public required ContentVersionInfo Info { get; init; }
    public string Title => Info.DisplayTitle;
    public string TimeAgoDisplay => TimeFormat.TimeAgo(Info.LastUsed);
    public string StatsDisplay => $"{Info.FileCount} files • {TimeFormat.SizeLabel(Info.TotalSizeBytes)}";
    [ObservableProperty] private bool _isSelected;
}

public partial class FolderNodeViewModel : ObservableObject
{
    public required string Name { get; init; }
    public required string Prefix { get; init; }
    public required int TotalFiles { get; init; }
    public string CountDisplay => TotalFiles.ToString();
    [ObservableProperty] private bool _isSelected;
}

public partial class FileItemViewModel : ObservableObject
{
    public required ContentFileInfo Info { get; init; }
    public string Path => Info.Path;
    public string Name => System.IO.Path.GetFileName(Info.Path);
    public string Directory => System.IO.Path.GetDirectoryName(Info.Path) ?? "";
    public string SizeDisplay => TimeFormat.SizeLabel(Info.SizeBytes);
    public string Compression => Info.Compression;
    [ObservableProperty] private bool _isSelected;
}

public partial class ExplorerEntryViewModel : ObservableObject
{
    public required bool IsFolder { get; init; }
    public bool IsParent { get; init; }
    public required string Name { get; init; }
    public string TargetPrefix { get; init; } = "";
    public FileItemViewModel? FileItem { get; init; }
    public string IconKind { get; init; } = "storage";
    public string TypeBadge { get; init; } = "";
    public string SizeDisplay { get; init; } = "";
    public string Compression { get; init; } = "";
    public bool HasCompression => !string.IsNullOrEmpty(Compression);
    public bool IsFile => !IsFolder;
    [ObservableProperty] private bool _isSelected;
}

public partial class ToolFilterChipViewModel : ObservableObject
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    [ObservableProperty] private bool _isChecked;
}

public partial class ToolsViewModel : ViewModelBase
{
    [ObservableProperty] private string? _selectedToolId;

    public IReadOnlyList<ToolInfo> Tools { get; }

    public ContentDecompileViewModel ContentDecompile { get; }

    public PackBuilderViewModel PackBuilder { get; }

    public ProxySettingsViewModel Proxy { get; }

    public CredentialsViewModel Credentials { get; }

    public IReadOnlyList<Extensibility.AddonCommand> AddonCommands { get; }

    public bool IsToolListVisible => SelectedToolId == null;
    public bool IsToolSelected => SelectedToolId != null;
    public bool IsContentToolSelected => SelectedToolId == "content";
    public bool IsPackBuilderToolSelected => SelectedToolId == "packbuilder";
    public bool IsProxyToolSelected => SelectedToolId == "proxy";
    public bool IsCredentialsToolSelected => SelectedToolId == "credentials";
    public string SelectedToolTitle => SelectedToolId switch
    {
        "packbuilder" => Loc.T("tools.packbuilder.name"),
        "proxy" => Loc.T("tools.proxy.name"),
        "credentials" => "Учётные данные",
        _ => Loc.T("tools.content.name")
    };
    public string SelectedToolDescription => SelectedToolId switch
    {
        "packbuilder" => Loc.T("tools.packbuilder.desc"),
        "proxy" => Loc.T("tools.proxy.desc"),
        "credentials" => "Сохранённые пароли, токены и статус авторизации аккаунтов.",
        _ => Loc.T("tools.content.desc")
    };

    public ToolsViewModel(Robuster.Modding.ModManager? modManager = null, ProxySettingsService? proxySettings = null,
                          AccountRepository? accountRepo = null, AuthApiClient? authApi = null,
                          Extensibility.AddonManager? addons = null, Action? onPackInstalled = null)
    {
        Tools =
        [
            new ToolInfo("content", Loc.T("tools.content.name"), Loc.T("tools.content.desc"), "terminal"),
            new ToolInfo("packbuilder", Loc.T("tools.packbuilder.name"), Loc.T("tools.packbuilder.desc"), "brush"),
            new ToolInfo("proxy", Loc.T("tools.proxy.name"), Loc.T("tools.proxy.desc"), "globe"),
            new ToolInfo("credentials", "Учётные данные", "Пароли, токены и статус аккаунтов SS14.", "key")
        ];
        AddonCommands = addons?.Commands ?? [];
        ContentDecompile = new ContentDecompileViewModel(modManager);
        PackBuilder = new PackBuilderViewModel(onPackInstalled);
        Proxy = new ProxySettingsViewModel(proxySettings ?? new ProxySettingsService(new ConfigRepository(new DatabaseService())));
        Credentials = new CredentialsViewModel(accountRepo ?? new AccountRepository(new DatabaseService()), authApi);
    }

    partial void OnSelectedToolIdChanged(string? value)
    {
        OnPropertyChanged(nameof(IsToolListVisible));
        OnPropertyChanged(nameof(IsToolSelected));
        OnPropertyChanged(nameof(IsContentToolSelected));
        OnPropertyChanged(nameof(IsPackBuilderToolSelected));
        OnPropertyChanged(nameof(IsProxyToolSelected));
        OnPropertyChanged(nameof(IsCredentialsToolSelected));
        OnPropertyChanged(nameof(SelectedToolTitle));
        OnPropertyChanged(nameof(SelectedToolDescription));
    }

    [RelayCommand]
    public async Task RunAddonCommandAsync(Extensibility.AddonCommand? command)
    {
        if (command == null) return;
        try { await command.Execute(); }
        catch (Exception ex) { Log.ForContext<ToolsViewModel>().Error(ex, "Addon command {Id} failed", command.Id); }
    }

    [RelayCommand]
    public void OpenTool(string? toolId)
    {
        if (!Tools.Any(tool => tool.Id == toolId)) return;
        SelectedToolId = toolId;
        if (toolId == "content")
            ContentDecompile.EnsureInitialized();
        else if (toolId == "packbuilder")
            PackBuilder.EnsureInitialized();
    }

    [RelayCommand]
    public void BackToTools()
    {
        SelectedToolId = null;
    }
}

public partial class ContentDecompileViewModel : ViewModelBase
{
    private static readonly string[] TextExtensions = [".txt", ".yaml", ".yml", ".json", ".xml", ".md", ".cfg", ".toml", ".ini", ".html", ".js", ".css", ".ftl", ".glsl", ".vert", ".frag", ".cs", ".lua", ".svg"];
    private static readonly (string Id, string LabelKey, string? Extension)[] ExtensionsFilters =
    [
        ("all", "tools.all", null),
        ("png", "PNG", ".png"),
        ("yaml", "YAML", ".yaml"),
        ("json", "JSON", ".json"),
        ("ogg", "OGG", ".ogg"),
        ("wav", "WAV", ".wav")
    ];

    private readonly ILogger _logger = Log.ForContext<ContentDecompileViewModel>();
    private readonly Robuster.Modding.ModManager? _modManager;
    private readonly Avalonia.Threading.DispatcherTimer _rsiTimer;
    private readonly List<string> _versionPaths = [];
    private CancellationTokenSource? _searchDebounce;
    private bool _reloadingFiles;
    private Dictionary<string, List<string>> _folderIndex = [];
    private Dictionary<string, int> _folderFileCounts = [];
    private byte[]? _cachedSoundBytes;
    private string _cachedSoundExtension = ".ogg";

    [ObservableProperty] private ObservableCollection<ContentSourceItemViewModel> _sources = [];
    [ObservableProperty] private ContentSourceItemViewModel? _selectedSource;
    [ObservableProperty] private ObservableCollection<VersionItemViewModel> _versions = [];
    [ObservableProperty] private VersionItemViewModel? _selectedVersion;
    [ObservableProperty] private ObservableCollection<FileItemViewModel> _filteredFiles = [];
    [ObservableProperty] private FileItemViewModel? _selectedFile;
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _selectedFilterId = "all";
    [ObservableProperty] private ObservableCollection<ToolFilterChipViewModel> _filters = [];
    [ObservableProperty] private bool _isLoadingVersions;
    [ObservableProperty] private bool _isLoadingFiles;
    [ObservableProperty] private string? _previewText;
    [ObservableProperty] private Bitmap? _previewImage;
    [ObservableProperty] private bool _hasNoPreview;
    [ObservableProperty] private bool _isPreviewLoading;
    [ObservableProperty] private bool _folderMode = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BreadcrumbSegments), nameof(HasParentFolder))] private string _currentFolder = "";
    [ObservableProperty] private ObservableCollection<FolderNodeViewModel> _currentFolders = [];
    [ObservableProperty] private ObservableCollection<FolderNodeViewModel> _rootFolders = [];
    [ObservableProperty] private ObservableCollection<FileItemViewModel> _currentFolderFiles = [];
    [ObservableProperty] private ObservableCollection<ExplorerEntryViewModel> _explorerEntries = [];
    [ObservableProperty] private ExplorerEntryViewModel? _selectedExplorerEntry;
    public bool HasParentFolder => !string.IsNullOrEmpty(CurrentFolder);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FilesTruncated), nameof(FilesSummary))] private int _totalFilesCount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FilesTruncated), nameof(FilesSummary))] private int _shownFilesCount;
    public bool FilesTruncated => ShownFilesCount < TotalFilesCount;
    public IReadOnlyList<BreadcrumbSegment> BreadcrumbSegments
    {
        get
        {
            var segments = new List<BreadcrumbSegment> { new("Content", "") };
            var parts = CurrentFolder.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var prefix = "";
            foreach (var part in parts)
            {
                prefix += part + "/";
                segments.Add(new BreadcrumbSegment(part, prefix));
            }
            return segments;
        }
    }
    public string FilesSummary => Loc.Current == Loc.English
        ? (FilesTruncated ? $"Found {TotalFilesCount} — showing first {ShownFilesCount}, refine the search" : $"Found: {TotalFilesCount}")
        : (FilesTruncated ? $"Найдено {TotalFilesCount} — показаны первые {ShownFilesCount}, уточните поиск" : $"Найдено: {TotalFilesCount}");
    [ObservableProperty] private bool _isExporting;
    [ObservableProperty] private double _exportProgress;
    [ObservableProperty] private string? _exportStatus;

    [ObservableProperty] private bool _isRsiMode;
    [ObservableProperty] private ObservableCollection<RsiStateViewModel> _rsiStates = [];
    [ObservableProperty] private RsiStateViewModel? _selectedRsiState;
    [ObservableProperty] private int _rsiScale = 2;

    [ObservableProperty] private bool _diffMode;
    [ObservableProperty] private ObservableCollection<DiffEntryViewModel> _diffEntries = [];
    [ObservableProperty] private VersionItemViewModel? _diffOtherVersion;
    [ObservableProperty] private bool _isDiffLoading;
    [ObservableProperty] private string? _diffSummary;
    public int RsiPreviewWidth => (SelectedRsiState?.FrameWidth ?? 32) * RsiScale;
    public int RsiPreviewHeight => (SelectedRsiState?.FrameHeight ?? 32) * RsiScale;

    [ObservableProperty] private bool _prototypesMode;
    [ObservableProperty] private bool _lintMode;
    [ObservableProperty] private string _prototypeQuery = "";
    [ObservableProperty] private ObservableCollection<PrototypeMatchViewModel> _prototypeMatches = [];
    [ObservableProperty] private bool _isPrototypeSearchRunning;
    [ObservableProperty] private string? _prototypesSummary;

    [ObservableProperty] private bool _isLintRunning;
    [ObservableProperty] private ObservableCollection<LintReportEntry> _lintReport = [];
    [ObservableProperty] private string? _lintSummary;

    [ObservableProperty] private bool _isSoundFile;
    [ObservableProperty] private bool _isSoundPlaying;
    [ObservableProperty] private string _soundMetaDisplay = "";
    [ObservableProperty] private string _soundElapsedLabel = "00:00";
    [ObservableProperty] private string _soundDurationLabel = "00:00";
    [ObservableProperty] private double _soundProgressPercent;
    [ObservableProperty] private double _soundVolume = 0.85;
    [ObservableProperty] private string? _soundError;

    private ContentExplorer Explorer => new(SelectedSource?.Source.Path ?? "");

    public ContentDecompileViewModel(Robuster.Modding.ModManager? modManager = null)
    {
        _modManager = modManager;
        SoundPlayerService.PlaybackStopped += () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            IsSoundPlaying = false;
            SoundProgressPercent = 0;
            SoundElapsedLabel = "00:00";
        });
        SoundPlayerService.PlaybackProgress += (elapsed, total) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            SoundElapsedLabel = FormatTime(elapsed);
            SoundDurationLabel = FormatTime(total);
            SoundProgressPercent = total.TotalSeconds > 0 ? Math.Clamp(elapsed.TotalSeconds / total.TotalSeconds * 100.0, 0, 100) : 0;
        });
        _rsiTimer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(250), Avalonia.Threading.DispatcherPriority.Render, (_, _) => AdvanceRsiFrame());
        foreach (var (id, labelKey, _) in ExtensionsFilters)
        {
            _filters.Add(new ToolFilterChipViewModel
            {
                Id = id,
                Label = labelKey == "tools.all" ? Loc.T("tools.all") : labelKey,
                IsChecked = id == "all"
            });
        }
    }

    private bool _contentInitialized;

    public void EnsureInitialized()
    {
        if (_contentInitialized) return;
        _contentInitialized = true;
        LoadSources();
    }

    [RelayCommand]
    public void LoadSources()
    {
        var sources = ContentExplorer.DiscoverSources();
        var previous = SelectedSource?.Source.Path;
        Sources = new ObservableCollection<ContentSourceItemViewModel>(
            sources.Select(source => new ContentSourceItemViewModel { Source = source }));
        SelectedSource = Sources.FirstOrDefault(source => source.Source.Path == previous) ?? Sources.FirstOrDefault();
    }

    partial void OnSelectedSourceChanged(ContentSourceItemViewModel? value)
    {
        Versions = [];
        SelectedVersion = null;
        if (value != null) _ = LoadVersionsWithTimeoutAsync();
    }

    [RelayCommand]
    public async Task LoadVersionsAsync()
    {
        if (IsLoadingVersions || !Explorer.HasDatabase)
        {
            if (!Explorer.HasDatabase) Versions = [];
            return;
        }

        IsLoadingVersions = true;
        try
        {
            var versions = await Task.Run(() => Explorer.GetVersionsAsync());
            var previous = SelectedVersion?.Info.Id;
            Versions = new ObservableCollection<VersionItemViewModel>(
                versions.Select(v => new VersionItemViewModel { Info = v }));
            if (SelectedVersion == null || Versions.All(v => v.Info.Id != previous))
                SelectedVersion = Versions.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to list content versions from {Path}", Explorer.DbPath);
        }
        finally
        {
            IsLoadingVersions = false;
        }
    }

    private async Task LoadVersionsWithTimeoutAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await LoadVersionsAsync().WaitAsync(cts.Token);
        }
        catch (TimeoutException)
        {
            _logger.Warning("Loading content versions timed out after 30 seconds");
            IsLoadingVersions = false;
            Versions = [];
        }
    }

    [RelayCommand]
    public void SelectVersion(VersionItemViewModel? version)
    {
        if (version == null) return;
        foreach (var item in Versions) item.IsSelected = item == version;
        SelectedVersion = version;
    }

    partial void OnSelectedVersionChanged(VersionItemViewModel? value)
    {
        FilteredFiles = [];
        CurrentFolders = [];
        RootFolders = [];
        CurrentFolderFiles = [];
        ExplorerEntries = [];
        SelectedExplorerEntry = null;
        CurrentFolder = "";
        _folderIndex = [];
        _folderFileCounts = [];
        TotalFilesCount = 0;
        ShownFilesCount = 0;
        SelectedFile = null;
        ClearPreview();
        if (value != null)
        {
            _ = BuildFolderIndexWithTimeoutAsync(value.Info.Id);
            _ = ReloadFilesWithTimeoutAsync();
        }
    }

    private async Task BuildFolderIndexWithTimeoutAsync(long versionId)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await BuildFolderIndexAsync(versionId).WaitAsync(cts.Token);
        }
        catch (TimeoutException)
        {
            _logger.Warning("Building folder index timed out for version {VersionId}", versionId);
        }
    }

    private async Task BuildFolderIndexAsync(long versionId, CancellationToken cancellationToken = default)
    {
        try
        {
            var paths = await Task.Run(() => Explorer.GetAllPathsAsync(versionId, cancellationToken), cancellationToken);
            _versionPaths.Clear();
            _versionPaths.AddRange(paths);
            var folders = new Dictionary<string, SortedSet<string>>();
            var counts = new Dictionary<string, int>();

            foreach (var path in paths)
            {
                var index = 0;
                while (true)
                {
                    var slash = path.IndexOf('/', index);
                    if (slash < 0) break;

                    var prefix = path[..(slash + 1)];
                    var rest = path[(slash + 1)..];
                    if (!folders.TryGetValue(prefix, out var children))
                    {
                        children = [];
                        folders[prefix] = children;
                    }
                    var childEnd = rest.IndexOf('/');
                    children.Add(childEnd < 0 ? rest : rest[..childEnd]);

                    counts.TryGetValue(prefix, out var count);
                    counts[prefix] = count + 1;
                    index = slash + 1;
                }
            }

            _folderIndex = folders.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
            _folderIndex[""] = [.. folders.Keys.Select(k => k.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)];
            _folderFileCounts = counts;
            _folderFileCounts[""] = paths.Count;
            var roots = _folderIndex.GetValueOrDefault("") ?? [];
            RootFolders = new ObservableCollection<FolderNodeViewModel>(
                roots.Where(child => child.Length > 0)
                    .OrderBy(child => child, StringComparer.OrdinalIgnoreCase)
                    .Select(child =>
                    {
                        var childPrefix = child + "/";
                        return new FolderNodeViewModel
                        {
                            Name = child,
                            Prefix = childPrefix,
                            TotalFiles = _folderFileCounts.GetValueOrDefault(childPrefix)
                        };
                    }));
            if (FolderMode) OpenFolder(CurrentFolder);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to build folder index for version {VersionId}", versionId);
        }
    }

    [RelayCommand]
    public void OpenFolder(string? prefix)
    {
        if (prefix == null) return;
        FolderMode = true;
        CurrentFolder = prefix;
        SelectedFile = null;
        SelectedExplorerEntry = null;
        ClearPreview();

        foreach (var root in RootFolders)
            root.IsSelected = string.Equals(prefix, root.Prefix, StringComparison.OrdinalIgnoreCase) ||
                              prefix.StartsWith(root.Prefix, StringComparison.OrdinalIgnoreCase);

        CurrentFolders = new ObservableCollection<FolderNodeViewModel>(
            (_folderIndex.GetValueOrDefault(prefix) ?? [])
                .Where(child => child.Length > 0)
                .OrderBy(child => child, StringComparer.OrdinalIgnoreCase)
                .Select(child =>
                {
                    var childPrefix = prefix + child + "/";
                    return new FolderNodeViewModel
                    {
                        Name = child,
                        Prefix = childPrefix,
                        TotalFiles = _folderFileCounts.GetValueOrDefault(childPrefix)
                    };
                }));

        RebuildExplorerEntries();
        _ = LoadFolderFilesAsync();
    }

    [RelayCommand]
    public void NavigateUp()
    {
        if (string.IsNullOrEmpty(CurrentFolder)) return;
        OpenFolder(GetParentPrefix(CurrentFolder));
    }

    private static string GetParentPrefix(string folderPrefix)
    {
        var trimmed = folderPrefix.TrimEnd('/');
        var lastSlash = trimmed.LastIndexOf('/');
        return lastSlash < 0 ? "" : trimmed[..(lastSlash + 1)];
    }

    private void RebuildExplorerEntries()
    {
        var entries = new List<ExplorerEntryViewModel>();
        if (!string.IsNullOrEmpty(CurrentFolder))
        {
            var parent = GetParentPrefix(CurrentFolder);
            var parentLabel = string.IsNullOrEmpty(parent) ? "Content" : parent.TrimEnd('/').Split('/').Last();
            entries.Add(new ExplorerEntryViewModel
            {
                IsFolder = true,
                IsParent = true,
                Name = $".. ({parentLabel})",
                TargetPrefix = parent,
                IconKind = "left",
                TypeBadge = "ВВЕРХ"
            });
        }

        foreach (var folder in CurrentFolders)
        {
            var isRsi = folder.Name.EndsWith(".rsi", StringComparison.OrdinalIgnoreCase);
            entries.Add(new ExplorerEntryViewModel
            {
                IsFolder = true,
                Name = folder.Name,
                TargetPrefix = folder.Prefix,
                IconKind = isRsi ? "brush" : "folder",
                TypeBadge = isRsi ? "RSI" : "ПАПКА",
                SizeDisplay = $"{folder.TotalFiles} ф."
            });
        }

        foreach (var file in CurrentFolderFiles)
        {
            var ext = System.IO.Path.GetExtension(file.Name).TrimStart('.').ToUpperInvariant();
            entries.Add(new ExplorerEntryViewModel
            {
                IsFolder = false,
                Name = file.Name,
                FileItem = file,
                IconKind = ResolveFileIcon(file.Name),
                TypeBadge = string.IsNullOrEmpty(ext) ? "FILE" : ext,
                SizeDisplay = file.SizeDisplay,
                Compression = file.Compression,
                IsSelected = SelectedFile != null && file.Path == SelectedFile.Path
            });
        }

        ExplorerEntries = new ObservableCollection<ExplorerEntryViewModel>(entries);
    }

    private static string ResolveFileIcon(string name)
    {
        var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
        return ext switch
        {
            ".ogg" or ".wav" => "signal",
            ".png" or ".jpg" or ".jpeg" => "brush",
            ".yml" or ".yaml" or ".json" or ".ftl" or ".xml" => "mods",
            ".dll" or ".cs" or ".lua" or ".glsl" => "terminal",
            _ => "storage"
        };
    }

    [RelayCommand]
    public void OpenExplorerEntry(ExplorerEntryViewModel? entry)
    {
        if (entry == null) return;
        if (entry.IsFolder)
        {
            OpenFolder(entry.TargetPrefix);
            return;
        }
        if (entry.FileItem != null)
        {
            SelectedExplorerEntry = entry;
            foreach (var item in ExplorerEntries) item.IsSelected = item == entry;
            SelectFile(entry.FileItem);
        }
    }

    private async Task LoadFolderFilesAsync()
    {
        if (SelectedVersion == null) return;
        IsLoadingFiles = true;
        try
        {
            var versionId = SelectedVersion.Info.Id;
            var folder = CurrentFolder;
            var page = await Task.Run(() => Explorer.GetFilesInFolderAsync(versionId, folder, 1000));
            CurrentFolderFiles = new ObservableCollection<FileItemViewModel>(
                page.Files.Select(file => new FileItemViewModel { Info = file }));
            TotalFilesCount = page.TotalCount;
            ShownFilesCount = page.Files.Count;
            RebuildExplorerEntries();
            if (folder.EndsWith(".rsi/", StringComparison.OrdinalIgnoreCase))
            {
                var meta = CurrentFolderFiles.FirstOrDefault(f =>
                    f.Name.Equals("meta.json", StringComparison.OrdinalIgnoreCase) ||
                    f.Name.Equals("meta.yml", StringComparison.OrdinalIgnoreCase));
                if (meta != null) SelectFile(meta);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to list folder files for {Folder}", CurrentFolder);
        }
        finally
        {
            IsLoadingFiles = false;
        }
    }

    [RelayCommand]
    public void ShowFolderMode()
    {
        FolderMode = true;
        OpenFolder(CurrentFolder);
    }

    [RelayCommand]
    public void ShowListMode()
    {
        FolderMode = false;
        _ = ReloadFilesAsync();
    }

    private IReadOnlyList<string>? ActiveExtensions
    {
        get
        {
            var extension = ExtensionsFilters.FirstOrDefault(f => f.Id == SelectedFilterId).Extension;
            if (extension == null) return null;
            return extension == ".yaml" ? [".yaml", ".yml"] : [extension];
        }
    }

    private async Task ReloadFilesWithTimeoutAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await ReloadFilesAsync().WaitAsync(cts.Token);
        }
        catch (TimeoutException)
        {
            _logger.Warning("Loading content files timed out after 30 seconds");
            IsLoadingFiles = false;
            _reloadingFiles = false;
        }
    }

    private async Task ReloadFilesAsync()
    {
        if (SelectedVersion == null || _reloadingFiles) return;
        _reloadingFiles = true;
        IsLoadingFiles = true;
        try
        {
            var versionId = SelectedVersion.Info.Id;
            var query = SearchQuery;
            var extensions = ActiveExtensions;
            var page = await Task.Run(() => Explorer.GetFilesAsync(versionId, query, extensions, 1000));
            FilteredFiles = new ObservableCollection<FileItemViewModel>(
                page.Files.Select(file => new FileItemViewModel { Info = file }));
            TotalFilesCount = page.TotalCount;
            ShownFilesCount = page.Files.Count;
            SelectedFile = null;
            ClearPreview();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to list content files for version {VersionId}", SelectedVersion.Info.Id);
        }
        finally
        {
            IsLoadingFiles = false;
            _reloadingFiles = false;
        }
    }

    partial void OnSearchQueryChanged(string value)
    {
        if (FolderMode && !string.IsNullOrWhiteSpace(value))
            FolderMode = false;
        _searchDebounce?.Cancel();
        _searchDebounce = new CancellationTokenSource();
        var token = _searchDebounce.Token;
        _ = Task.Delay(300, token).ContinueWith(_ =>
        {
            if (!token.IsCancellationRequested) _ = ReloadFilesAsync();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    [RelayCommand]
    public void SelectFilter(string? filterId)
    {
        if (string.IsNullOrEmpty(filterId)) return;
        SelectedFilterId = filterId;
        foreach (var chip in Filters) chip.IsChecked = chip.Id == filterId;
    }

    partial void OnSelectedFilterIdChanged(string value) => _ = ReloadFilesAsync();

    [RelayCommand]
    public void SelectFile(FileItemViewModel? file)
    {
        if (file == null) return;
        foreach (var item in FilteredFiles) item.IsSelected = item.Path == file.Path;
        foreach (var entry in ExplorerEntries) entry.IsSelected = !entry.IsFolder && entry.FileItem?.Path == file.Path;
        SelectedFile = file;
    }

    partial void OnSelectedFileChanged(FileItemViewModel? value)
    {
        ClearPreview();
        if (value != null && SelectedVersion != null)
            _ = LoadPreviewAsync(SelectedVersion.Info.Id, value);
    }

    private async Task LoadPreviewAsync(long versionId, FileItemViewModel file)
    {
        IsPreviewLoading = true;
        try
        {
            var extension = System.IO.Path.GetExtension(file.Path).ToLowerInvariant();
            if (file.Info.SizeBytes > 8 * 1024 * 1024)
            {
                HasNoPreview = true;
                return;
            }

            if (extension == ".ogg" || extension == ".wav")
            {
                var audioBytes = await Task.Run(() => Explorer.ReadFileAsync(versionId, file.Path));
                if (SelectedFile?.Path != file.Path) return;
                _cachedSoundBytes = audioBytes;
                _cachedSoundExtension = extension;
                IsSoundFile = true;
                var meta = SoundPlayerService.Inspect(audioBytes, extension);
                if (meta != null)
                {
                    SoundDurationLabel = FormatTime(meta.Duration);
                    var chLabel = meta.Channels == 1 ? "Mono" : "Stereo";
                    SoundMetaDisplay = $"{meta.Codec} • {meta.SampleRate} Гц • {chLabel}";
                }
                else
                {
                    SoundDurationLabel = "--:--";
                    SoundMetaDisplay = extension.TrimStart('.').ToUpperInvariant();
                }
                return;
            }

            if (file.Path.EndsWith(".rsi/meta.json", StringComparison.OrdinalIgnoreCase) || file.Path.EndsWith(".rsi/meta.yml", StringComparison.OrdinalIgnoreCase))
            {
                await LoadRsiAsync(versionId, file.Path);
                return;
            }

            var data = await Task.Run(() => Explorer.ReadFileAsync(versionId, file.Path));
            if (extension == ".png" || extension == ".jpg" || extension == ".jpeg")
            {
                using var stream = new MemoryStream(data);
                PreviewImage = Bitmap.DecodeToWidth(stream, 480);
            }
            else if (Array.IndexOf(TextExtensions, extension) >= 0 && data.Length <= 400_000)
            {
                PreviewText = System.Text.Encoding.UTF8.GetString(data);
            }
            else
            {
                HasNoPreview = true;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load preview for {Path}", file.Path);
            HasNoPreview = true;
        }
        finally
        {
            IsPreviewLoading = false;
        }
    }

    private sealed record RsiMeta(List<RsiStateViewModel> States);

    private async Task LoadRsiAsync(long versionId, string metaPath)
    {
        var folder = metaPath[..(metaPath.LastIndexOf('/') + 1)];
        var page = await Task.Run(() => Explorer.GetFilesInFolderAsync(versionId, folder, 2000));

        var states = await Task.Run(() =>
        {
            try
            {
                return BuildRsiStates(versionId, folder, page);
            }
            catch
            {
                return null;
            }
        });

        ClearRsi();
        if (states == null || states.Count == 0)
        {
            var raw = await Task.Run(() => Explorer.ReadFileAsync(versionId, metaPath));
            if (raw.Length <= 400_000) PreviewText = System.Text.Encoding.UTF8.GetString(raw);
            else HasNoPreview = true;
            return;
        }

        RsiStates = new ObservableCollection<RsiStateViewModel>(states);
        IsRsiMode = true;
        SelectedRsiState = RsiStates.FirstOrDefault();
    }

    private List<RsiStateViewModel>? BuildRsiStates(long versionId, string folder, FilesPage page)
    {
        var metaFile = page.Files.FirstOrDefault(f => f.Path.EndsWith("meta.json", StringComparison.OrdinalIgnoreCase));
        if (metaFile == null) return null;

        var metaData = Explorer.ReadFileAsync(versionId, metaFile.Path).GetAwaiter().GetResult();
        using var document = System.Text.Json.JsonDocument.Parse(metaData);
        var root = document.RootElement;
        var sizeX = 32;
        var sizeY = 32;
        if (root.TryGetProperty("size", out var sizeEl) && sizeEl.ValueKind == System.Text.Json.JsonValueKind.Array && sizeEl.GetArrayLength() >= 2)
        {
            sizeX = sizeEl[0].GetInt32();
            sizeY = sizeEl[1].GetInt32();
        }

        if (!root.TryGetProperty("states", out var statesEl) || statesEl.ValueKind != System.Text.Json.JsonValueKind.Array)
            return null;

        var states = new List<RsiStateViewModel>();
        foreach (var stateEl in statesEl.EnumerateArray())
        {
            if (!stateEl.TryGetProperty("name", out var nameEl)) continue;
            var name = nameEl.GetString() ?? "";

            var delays = new List<double>();
            if (stateEl.TryGetProperty("delays", out var delaysEl) && delaysEl.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var delay in delaysEl.EnumerateArray())
                {
                    if (delay.ValueKind == System.Text.Json.JsonValueKind.Array && delay.GetArrayLength() > 0)
                        delays.Add(delay[0].GetDouble() * 1000);
                    else if (delay.ValueKind == System.Text.Json.JsonValueKind.Number)
                        delays.Add(delay.GetDouble() * 1000);
                }
            }

            var frameNames = new List<string>();
            if (stateEl.TryGetProperty("frames", out var framesEl) && framesEl.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var frame in framesEl.EnumerateArray())
                {
                    if (frame.ValueKind == System.Text.Json.JsonValueKind.String) frameNames.Add(frame.GetString() ?? "");
                    else if (frame.ValueKind == System.Text.Json.JsonValueKind.Object && frame.TryGetProperty("name", out var fn))
                        frameNames.Add(fn.GetString() ?? "");
                }
            }
            else
            {
                var count = delays.Count > 0 ? delays.Count : 1;
                for (var i = 0; i < count; i++) frameNames.Add($"{i}.png");
            }

            var frames = new List<Bitmap>();
            foreach (var frameName in frameNames)
            {
                var frameFile = page.Files.FirstOrDefault(f => f.Path == folder + frameName);
                if (frameFile == null) continue;
                var png = Explorer.ReadFileAsync(versionId, frameFile.Path).GetAwaiter().GetResult();
                using var stream = new MemoryStream(png);
                frames.Add(new Bitmap(stream));
            }
            if (frames.Count == 0) continue;
            if (delays.Count == 0) delays.AddRange(Enumerable.Repeat(250.0, frames.Count));

            states.Add(new RsiStateViewModel
            {
                Name = name,
                Frames = [.. frames],
                DelaysMs = [.. delays],
                FrameWidth = sizeX,
                FrameHeight = sizeY,
                FrameIndex = 0
            });
        }

        return states;
    }

    private void ClearRsi()
    {
        _rsiTimer.Stop();
        foreach (var state in RsiStates)
            foreach (var frame in state.Frames)
                frame.Dispose();
        RsiStates = [];
        SelectedRsiState = null;
        IsRsiMode = false;
    }

    partial void OnSelectedRsiStateChanged(RsiStateViewModel? value)
    {
        OnPropertyChanged(nameof(RsiPreviewWidth));
        OnPropertyChanged(nameof(RsiPreviewHeight));
        if (value == null)
        {
            _rsiTimer.Stop();
            return;
        }
        value.FrameIndex = 0;
        _rsiTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(30, value.DelaysMs[0]));
        _rsiTimer.Start();
    }

    partial void OnRsiScaleChanged(int value)
    {
        OnPropertyChanged(nameof(RsiPreviewWidth));
        OnPropertyChanged(nameof(RsiPreviewHeight));
    }

    private void AdvanceRsiFrame()
    {
        var state = SelectedRsiState;
        if (state == null) return;
        var next = (state.FrameIndex + 1) % state.Frames.Length;
        state.FrameIndex = next;
        _rsiTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(30, state.DelaysMs[Math.Min(next, state.DelaysMs.Length - 1)]));
        OnPropertyChanged(nameof(SelectedRsiState));
    }

    [RelayCommand]
    public void SetRsiScale(string? scale)
    {
        if (int.TryParse(scale, out var parsed))
            RsiScale = Math.Clamp(parsed, 1, 8);
    }

    partial void OnSoundVolumeChanged(double value) => SoundPlayerService.SetVolume((float)value);

    private static string FormatTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}";
    }

    [RelayCommand]
    public async Task PlaySoundAsync()
    {
        if (SelectedFile == null || SelectedVersion == null) return;
        try
        {
            SoundError = null;
            var ext = System.IO.Path.GetExtension(SelectedFile.Path).ToLowerInvariant();
            var data = _cachedSoundBytes ?? await Task.Run(() => Explorer.ReadFileAsync(SelectedVersion.Info.Id, SelectedFile.Path));
            _cachedSoundBytes = data;
            _cachedSoundExtension = string.IsNullOrEmpty(ext) ? _cachedSoundExtension : ext;
            SoundPlayerService.SetVolume((float)SoundVolume);
            var meta = SoundPlayerService.Play(data, _cachedSoundExtension);
            if (meta != null)
            {
                SoundDurationLabel = FormatTime(meta.Duration);
                var chLabel = meta.Channels == 1 ? "Mono" : "Stereo";
                SoundMetaDisplay = $"{meta.Codec} • {meta.SampleRate} Гц • {chLabel}";
            }
            IsSoundPlaying = SoundPlayerService.IsPlaying;
            if (!IsSoundPlaying)
                SoundError = "Устройство воспроизведения недоступно или формат не поддерживается.";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to play sound {Path}", SelectedFile.Path);
            SoundError = ex.Message;
        }
    }

    [RelayCommand]
    public void StopSound()
    {
        SoundPlayerService.Stop();
        IsSoundPlaying = false;
    }

    [RelayCommand]
    public async Task RunDiffAsync()
    {
        if (SelectedVersion == null || DiffOtherVersion == null || IsDiffLoading) return;
        IsDiffLoading = true;
        try
        {
            var a = SelectedVersion.Info.Id;
            var b = DiffOtherVersion.Info.Id;
            var entries = await Task.Run(() => Explorer.GetDiffAsync(a, b));
            DiffEntries = new ObservableCollection<DiffEntryViewModel>(
                entries.Select(e => new DiffEntryViewModel { Kind = e.Kind, Path = e.Path, SizeDisplay = TimeFormat.SizeLabel(e.SizeBytes) }));
            var added = entries.Count(e => e.Kind == Robuster.Engine.Content.ContentDiffKind.Added);
            var removed = entries.Count(e => e.Kind == Robuster.Engine.Content.ContentDiffKind.Removed);
            var changed = entries.Count(e => e.Kind == Robuster.Engine.Content.ContentDiffKind.Changed);
            DiffSummary = Loc.Current == Loc.English
                ? $"Added: {added} • Removed: {removed} • Changed: {changed}"
                : $"Добавлено: {added} • Удалено: {removed} • Изменено: {changed}";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to diff versions");
            DiffSummary = Loc.T("tools.exportFailed");
        }
        finally
        {
            IsDiffLoading = false;
        }
    }

    [RelayCommand]
    public void ToggleDiffMode()
    {
        DiffMode = !DiffMode;
        if (DiffMode)
        {
            PrototypesMode = false;
            DiffOtherVersion = Versions.FirstOrDefault(v => v != SelectedVersion);
        }
    }

    [RelayCommand]
    public void ToggleLintMode()
    {
        LintMode = !LintMode;
        if (LintMode)
        {
            DiffMode = false;
            PrototypesMode = false;
            _ = LintModsAsync();
        }
    }

    [RelayCommand]
    public void TogglePrototypesMode()
    {
        PrototypesMode = !PrototypesMode;
        if (PrototypesMode)
        {
            DiffMode = false;
            var prototypes = _versionPaths.Where(p => p.StartsWith("Prototypes/", StringComparison.OrdinalIgnoreCase)).ToList();
            var groups = prototypes
                .Select(p => p.Split('/').Length > 1 ? p.Split('/')[1] : p)
                .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count());
            PrototypesSummary = Loc.Current == Loc.English
                ? $"Prototypes: {prototypes.Count} files — " + string.Join(", ", groups.Take(6).Select(g => $"{g.Key} ({g.Count()})"))
                : $"Прототипов: {prototypes.Count} файлов — " + string.Join(", ", groups.Take(6).Select(g => $"{g.Key} ({g.Count()})"));
        }
    }

    [RelayCommand]
    public async Task SearchPrototypesAsync()
    {
        if (IsPrototypeSearchRunning) return;
        var query = PrototypeQuery.Trim();
        if (query.Length == 0 || SelectedVersion == null)
        {
            PrototypeMatches = [];
            return;
        }

        IsPrototypeSearchRunning = true;
        try
        {
            var versionId = SelectedVersion.Info.Id;
            var candidates = _versionPaths
                .Where(p => p.StartsWith("Prototypes/", StringComparison.OrdinalIgnoreCase) &&
                            (p.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)))
                .Take(400)
                .ToList();

            var matches = new List<PrototypeMatchViewModel>();
            foreach (var candidate in candidates)
            {
                if (matches.Count >= 100) break;
                try
                {
                    var data = await Task.Run(() => Explorer.ReadFileAsync(versionId, candidate));
                    var text = System.Text.Encoding.UTF8.GetString(data);
                    var lineIndex = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                    if (lineIndex < 0) continue;
                    var lineStart = text.LastIndexOf('\n', lineIndex);
                    var lineEnd = text.IndexOf('\n', lineIndex);
                    var line = text[(lineStart + 1)..(lineEnd < 0 ? text.Length : lineEnd)].Trim();
                    matches.Add(new PrototypeMatchViewModel { Path = candidate, MatchedLine = line, Snippet = line });
                }
                catch
                {
                }
            }
            PrototypeMatches = new ObservableCollection<PrototypeMatchViewModel>(matches);
        }
        finally
        {
            IsPrototypeSearchRunning = false;
        }
    }

    [RelayCommand]
    public void OpenPrototypeMatch(PrototypeMatchViewModel? match)
    {
        if (match == null) return;
        PrototypesMode = false;
        SelectedFile = new FileItemViewModel { Info = new Robuster.Engine.Content.ContentFileInfo(match.Path, 0, "raw") };
    }

    [RelayCommand]
    public async Task LintModsAsync()
    {
        if (IsLintRunning) return;
        if (_modManager == null || _modManager.Mods.Count == 0)
        {
            LintSummary = Loc.T("tools.lintNoHooks");
            return;
        }
        if (SelectedVersion == null) return;

        IsLintRunning = true;
        try
        {
            var versionId = SelectedVersion.Info.Id;
            var assemblyPaths = _versionPaths
                .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (assemblyPaths.Count == 0)
            {
                LintSummary = Loc.T("tools.lintNoAssemblies");
                return;
            }

            var typeNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var assemblyPath in assemblyPaths)
            {
                try
                {
                    var bytes = await Task.Run(() => Explorer.ReadFileAsync(versionId, assemblyPath));
                    using var stream = new MemoryStream(bytes);
                    using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
                    if (!pe.HasMetadata) continue;
                    var reader = pe.GetMetadataReader();
                    foreach (var handle in reader.TypeDefinitions)
                    {
                        var full = Robuster.Modding.Analysis.MetadataHelper.FullTypeName(reader, handle);
                        typeNames.Add(full);
                        var lastDot = full.LastIndexOf('.');
                        if (lastDot >= 0) typeNames.Add(full[(lastDot + 1)..]);
                    }
                }
                catch
                {
                }
            }

            var report = new List<LintReportEntry>();
            foreach (var mod in _modManager.Mods)
            {
                if (mod is not Robuster.Modding.CatalogMod catalog) continue;
                foreach (var hook in catalog.Hooks)
                {
                    if (string.IsNullOrEmpty(hook.TargetType) || hook.TargetType is "Engine" or "UnknownTarget") continue;
                    var target = Robuster.Modding.Analysis.PatchHeuristics.CleanTypeName(hook.TargetType);
                    report.Add(new LintReportEntry(mod.Name, hook.HookKind, target, typeNames.Contains(target)));
                }
            }

            LintReport = new ObservableCollection<LintReportEntry>(report);
            var found = report.Count(r => r.Found);
            LintSummary = Loc.Current == Loc.English
                ? $"Hooks checked: {report.Count} • targets found: {found} • missing: {report.Count - found}"
                : $"Проверено хуков: {report.Count} • целей найдено: {found} • отсутствует: {report.Count - found}";
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Mod lint failed");
            LintSummary = Loc.T("tools.exportFailed");
        }
        finally
        {
            IsLintRunning = false;
        }
    }

    private void ClearPreview()
    {
        var oldImage = PreviewImage;
        PreviewText = null;
        PreviewImage = null;
        HasNoPreview = false;
        IsSoundFile = false;
        _cachedSoundBytes = null;
        SoundMetaDisplay = "";
        SoundElapsedLabel = "00:00";
        SoundDurationLabel = "00:00";
        SoundProgressPercent = 0;
        SoundError = null;
        oldImage?.Dispose();
        StopSound();
        ClearRsi();
    }

    public async Task<byte[]?> ReadSelectedFileBytesAsync()
    {
        if (SelectedFile == null || SelectedVersion == null) return null;
        return await Task.Run(() => Explorer.ReadFileAsync(SelectedVersion.Info.Id, SelectedFile.Path));
    }

    public void MarkFileExported(string path)
    {
        ExportStatus = Loc.T("tools.exportDone");
    }

    public async Task ExportVersionToAsync(string targetDirectory)
    {
        if (SelectedVersion == null) return;
        IsExporting = true;
        ExportProgress = 0;
        ExportStatus = Loc.T("tools.exporting");
        var progress = new Progress<int>(value => ExportProgress = value);
        try
        {
            await Task.Run(() => Explorer.ExportVersionAsync(SelectedVersion.Info.Id, targetDirectory, progress));
            ExportStatus = Loc.T("tools.exportDone");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to export version {VersionId}", SelectedVersion.Info.Id);
            ExportStatus = Loc.T("tools.exportFailed");
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    public void RefreshContent()
    {
        LoadSources();
        _ = LoadVersionsAsync();
    }
}

public partial class CredentialsViewModel : ViewModelBase
{
    private readonly AccountRepository _accountRepo;
    private readonly AuthApiClient _authApi;

    [ObservableProperty] private ObservableCollection<AccountItemViewModel> _accounts = [];
    [ObservableProperty] private AccountItemViewModel? _selectedAccount;
    [ObservableProperty] private bool _showToken;
    [ObservableProperty] private bool _showPassword = true;

    public CredentialsViewModel(AccountRepository accountRepo, AuthApiClient? authApi = null)
    {
        _accountRepo = accountRepo;
        _authApi = authApi ?? new AuthApiClient();
        _ = LoadAccountsAsync();
    }

    [RelayCommand]
    public async Task LoadAccountsAsync()
    {
        var accounts = await _accountRepo.GetAllAccountsAsync();
        var numbers = accounts
            .OrderBy(a => a.CreatedAt)
            .Select((a, i) => (a.UserId, Number: i + 1))
            .ToDictionary(entry => entry.UserId, entry => entry.Number);
        Accounts = new ObservableCollection<AccountItemViewModel>(
            accounts.Select(a => new AccountItemViewModel { Number = numbers.GetValueOrDefault(a.UserId, 0), Account = a }));
        var selectedId = SelectedAccount?.Account.UserId;
        SelectedAccount = Accounts.FirstOrDefault(a => a.Account.UserId == selectedId)
                          ?? Accounts.FirstOrDefault(a => a.Account.IsActive)
                          ?? Accounts.FirstOrDefault();
    }

    [RelayCommand]
    public void SelectAccount(AccountItemViewModel? account)
    {
        if (account == null) return;
        SelectedAccount = account;
        ShowToken = false;
        ShowPassword = false;
    }

    [RelayCommand]
    public void ToggleTokenVisibility() => ShowToken = !ShowToken;

    [RelayCommand]
    public void TogglePasswordVisibility() => ShowPassword = !ShowPassword;
}
