using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Robuster.App.ViewModels;

public partial class NavigationItemViewModel : ObservableObject
{
    [ObservableProperty] private string _id = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NavigationLabel))] private string _title = "";
    [ObservableProperty] private string _iconKey = "IconServer";
    [ObservableProperty] private string _iconName = "server";
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private int _badgeCount;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBadge))] private string? _badgeText;
    [ObservableProperty] private bool _isAccentBadge;
    [ObservableProperty] private string _section = "";
    [ObservableProperty] private string? _shortTitle;

    public string NavigationLabel => ShortTitle ?? Title;
    public bool ShowSection => !string.IsNullOrEmpty(Section);
    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);

    public Geometry? IconGeometry => Application.Current != null &&
        Application.Current.TryFindResource(IconKey, out var resource) && resource is Geometry geometry ? geometry : null;

    partial void OnIconKeyChanged(string value) => OnPropertyChanged(nameof(IconGeometry));

    public Func<object> PageFactory { get; init; } = null!;
    public object? CachedPage { get; set; }
    public Func<object, object>? Decorator { get; set; }
}
