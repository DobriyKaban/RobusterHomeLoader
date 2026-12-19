namespace Robuster.App.ViewModels;

public partial class MainWindowViewModel
{
    public void HandleExternalUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return;
        var cleaned = uri.Trim().Trim('"');
        if (!cleaned.StartsWith("ss14://", StringComparison.OrdinalIgnoreCase) &&
            !cleaned.StartsWith("ss14s://", StringComparison.OrdinalIgnoreCase))
            return;

        if (!CanLaunch)
        {
            SetStatus($"Получена ссылка {cleaned}, но запуск уже выполняется.");
            return;
        }

        SetStatus($"Подключение по ссылке {cleaned}…");
        _ = LaunchServerAsync(cleaned);
    }
}
