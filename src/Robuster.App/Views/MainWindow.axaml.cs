using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Robuster.App.Views;

public partial class MainWindow : Window
{
    private static readonly Thickness MaximizedPad = new(8);

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Classes.Set("compact", ClientSize.Width < 1140 || ClientSize.Height < 720);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty)
        {
            var maximized = WindowState == WindowState.Maximized;
            if (RootLayout is not null) RootLayout.Margin = maximized ? MaximizedPad : default;
            if (MaxIcon is not null) MaxIcon.Kind = maximized ? "restore" : "max";
        }
    }

    private void TitleZone_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsWithinInteractive(e.Source as Visual)) return;

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && WindowState is not WindowState.Maximized)
        {
            BeginMoveDrag(e);
        }
    }

    private void TitleZone_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsWithinInteractive(e.Source as Visual)) return;

        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    /// <summary>
    /// Opens the in-window image editor overlay. Avoids a modal child window, which can
    /// freeze/crash on Windows when the owner is a transparent borderless window.
    /// </summary>
    public Task<ImageEditResult?> OpenImageEditorAsync(string imagePath)
    {
        var completion = new TaskCompletionSource<ImageEditResult?>();
        ImageEditor.Open(imagePath, result => completion.TrySetResult(result));
        return completion.Task;
    }

    private void Maximize_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private bool IsWithinInteractive(Visual? source)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, TitleZone))
        {
            if (current is Avalonia.Controls.Button
                or Avalonia.Controls.Primitives.ToggleButton
                or Avalonia.Controls.Primitives.Thumb
                or Avalonia.Controls.TextBox
                or Avalonia.Controls.ComboBox
                or Avalonia.Controls.Slider)
            {
                return true;
            }

            current = ((StyledElement)current).Parent as Visual;
        }

        return false;
    }
}
