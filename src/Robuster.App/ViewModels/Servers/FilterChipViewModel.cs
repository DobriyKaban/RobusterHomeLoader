using CommunityToolkit.Mvvm.ComponentModel;

namespace Robuster.App.ViewModels;

public partial class FilterChipViewModel : ObservableObject
{
    public string Tag { get; init; } = "";
    public string Label { get; init; } = "";
    public ServersViewModel? Parent { get; init; }
    [ObservableProperty] private bool _isChecked;
    partial void OnIsCheckedChanged(bool value) => Parent?.OnChipChanged(Tag, value);
}
