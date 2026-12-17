using Robuster.Extensibility;

namespace Robuster.Addon.Calculator;

public class CalculatorAddon : ILauncherAddon
{
    public string Id => "robuster.addon.calculator";
    public string Name => "Калькулятор";
    public string Version => "1.0.0";
    public string Author => "Robuster Team";
    public string Description => "Добавляет вкладку с калькулятором в лаунчер.";

    public Task InitializeAsync(IAddonContext context, CancellationToken cancellationToken = default)
    {
        context.RegisterNavigationTab(new AddonNavigationTab(
            Id: "calculator",
            Title: "Калькулятор",
            IconName: "terminal",
            ViewFactory: () => new CalculatorView(),
            Order: 40
        ));
        return Task.CompletedTask;
    }

    public Task ShutdownAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
