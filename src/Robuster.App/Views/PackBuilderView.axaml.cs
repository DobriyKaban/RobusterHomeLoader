using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class PackBuilderView : UserControl
{
    public PackBuilderView()
    {
        InitializeComponent();
        EntitiesListBox.ContainerPrepared += OnListContainerPrepared;
        RsisListBox.ContainerPrepared += OnListContainerPrepared;
        SourceRsiListBox.ContainerPrepared += OnListContainerPrepared;
    }

    private static void OnListContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        switch (e.Container.DataContext)
        {
            case PackEntityItemViewModel entityVm:
                _ = entityVm.LoadThumbAsync();
                break;
            case PackRsiItemViewModel rsiVm when rsiVm.DefaultStateVM != null:
                _ = rsiVm.DefaultStateVM.LoadThumbAsync(44);
                break;
        }
    }

    private PackBuilderViewModel? Vm => DataContext as PackBuilderViewModel;

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async void PickGameFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Папка игры (space-station-14 / Resources)",
            AllowMultiple = false
        });
        if (folders.Count > 0)
            await Vm.SetGameFolderAndScanAsync(folders[0].Path.LocalPath);
    }

    private async void PickIcon_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите PNG-иконку для ресурс-пака",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
        });
        if (files.Count > 0)
            Vm.IconPath = files[0].Path.LocalPath;
    }

    private async void PickReplacementPng_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите PNG для замены",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
        });
        if (files.Count > 0)
            Vm.SetReplacementPngFile(files[0].Path.LocalPath);
    }

    private async void PickReplacementFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Папка с RSI (png + meta.json)",
            AllowMultiple = false
        });
        if (folders.Count > 0)
            Vm.SetReplacementSourceFolder(folders[0].Path.LocalPath);
    }

    private async void SaveProject_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить проект ресурс-пака",
            SuggestedFileName = Vm.SuggestProjectFileName(),
            FileTypeChoices = [new FilePickerFileType("Robuster Pack Project") { Patterns = ["*.rpack", "*.mrespack"] }]
        });
        if (file != null)
            Vm.SaveProjectTo(file.Path.LocalPath);
    }

    private async void LoadProject_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Открыть проект ресурс-пака",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Pack Project") { Patterns = ["*.rpack", "*.mrespack"] }]
        });
        if (files.Count > 0)
            await Vm.LoadProjectFromAsync(files[0].Path.LocalPath);
    }

    private async void CompileZip_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var startFolder = await storage.TryGetFolderFromPathAsync(Vm.GetRememberedOutputDirectory());
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Собрать ресурс-пак в ZIP",
            SuggestedFileName = Vm.SuggestZipFileName(),
            SuggestedStartLocation = startFolder,
            FileTypeChoices = [new FilePickerFileType("ZIP Archive") { Patterns = ["*.zip"] }]
        });
        if (file != null)
            await Vm.CompileZipToAsync(file.Path.LocalPath);
    }

    private async void ExportFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm == null || Storage is not { } storage) return;
        var startFolder = await storage.TryGetFolderFromPathAsync(Vm.GetRememberedOutputDirectory());
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Куда экспортировать папку ресурс-пака",
            SuggestedStartLocation = startFolder,
            AllowMultiple = false
        });
        if (folders.Count > 0)
            await Vm.ExportFolderToAsync(folders[0].Path.LocalPath);
    }
}

