using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Core.Storage;
using Robuster.Extensibility;
using Robuster.Modding;

namespace Robuster.App.ViewModels;

public partial class ModsHubViewModel : ViewModelBase, IDisposable
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsPatchesTab), nameof(IsPacksTab), nameof(IsAddonsTab))]
    private int _selectedSubTab;

    public ModsViewModel Patches { get; set; }
    public ResourcePacksViewModel Packs { get; set; }
    public AddonsViewModel Addons { get; set; }

    public object Current => SelectedSubTab switch
    {
        1 => Packs,
        2 => Addons,
        _ => Patches
    };

    public bool IsPatchesTab => SelectedSubTab == 0;
    public bool IsPacksTab => SelectedSubTab == 1;
    public bool IsAddonsTab => SelectedSubTab == 2;

    public ModsHubViewModel(ModManager mods, ResourcePackManager packs, AddonManager addons, ConfigRepository? config = null,
        string? modsDirectory = null, string? packsDirectory = null, Robuster.Engine.RuntimeInjectorService? injector = null)
    {
        Patches = new ModsViewModel(mods, modsDirectory, config, injector);
        Packs = new ResourcePacksViewModel(packs, packsDirectory, config);
        Addons = new AddonsViewModel(addons);
    }

    [RelayCommand]
    public void SelectPatches() => SelectedSubTab = 0;

    [RelayCommand]
    public void SelectPacks() => SelectedSubTab = 1;

    [RelayCommand]
    public void SelectAddons() => SelectedSubTab = 2;

    public void Dispose()
    {
        Addons.Dispose();
        (Patches as IDisposable)?.Dispose();
        (Packs as IDisposable)?.Dispose();
    }
}
