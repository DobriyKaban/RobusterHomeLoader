using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Robuster.App.Controls;
using Robuster.App.Services;
using Robuster.App.ViewModels;

namespace Robuster.App.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
    }

    private static MenuItem Item(string header, string iconKind, string brushKey, string fallbackHex,
        System.Windows.Input.ICommand command, object parameter)
    {
        return new MenuItem
        {
            Header = header,
            Icon = new VectorIcon
            {
                Kind = iconKind,
                Width = 13,
                Height = 13,
                Foreground = ThemeBrushes.Resolve(brushKey, fallbackHex)
            },
            Command = command,
            CommandParameter = parameter
        };
    }

    private void ServerRow_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control) return;
        if (!e.GetCurrentPoint(control).Properties.IsRightButtonPressed) return;
        if (DataContext is not HomeViewModel home) return;

        var menu = new ContextMenu();
        switch (control.DataContext)
        {
            case ServerItemViewModel favorite:
                menu.Items.Add(favorite.IsFavorite
                    ? Item("Убрать из избранного", "star-filled", "Brass", "#C2A4F1", home.RemoveFavoriteCommand, favorite)
                    : Item("Добавить в избранное", "star", "Brass", "#C2A4F1", home.AddFavoriteCommand, favorite));
                break;
            case CustomServerItemViewModel custom:
                menu.Items.Add(Item("Добавить в избранное", "star", "Brass", "#C2A4F1", home.AddFavoriteCommand, custom));
                menu.Items.Add(Item("Удалить сервер", "trash", "Danger", "#E592AB", home.RemoveCustomServerCommand, custom));
                break;
            default:
                return;
        }

        menu.Open(control);
        e.Handled = true;
    }
}