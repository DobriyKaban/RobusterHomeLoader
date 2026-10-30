using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Robuster.UiTests.UiTestApplication))]

namespace Robuster.UiTests;

public sealed class UiTestApplication : Robuster.App.App
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UiTestApplication>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public override void OnFrameworkInitializationCompleted()
    {
    }
}
