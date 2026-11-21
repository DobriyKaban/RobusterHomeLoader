using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Core;
using Robuster.Core.Proxy;

namespace Robuster.App.ViewModels;

public partial class ProxySettingsViewModel : ViewModelBase
{
    private readonly ProxySettingsService _settings;

    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private string _selectedKind = "HTTP";
    [ObservableProperty] private string _host = "";
    [ObservableProperty] private string _port = "8080";
    [ObservableProperty] private string _username = "";
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private bool _isBusy;

    public IReadOnlyList<string> ProxyKinds { get; } = ["HTTP", "SOCKS5"];

    public ProxySettingsViewModel(ProxySettingsService settings)
    {
        _settings = settings;
        var config = settings.Current;
        IsEnabled = config.Enabled;
        Host = config.Host;
        Port = config.Port > 0 ? config.Port.ToString() : "8080";
        Username = config.Username;
        Password = config.Password;
        SelectedKind = config.Kind == ProxyKind.Socks5 ? "SOCKS5" : "HTTP";
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (IsBusy) return;

        var config = BuildConfig();
        if (IsEnabled && (config == null || !config.IsComplete))
        {
            HasError = true;
            StatusMessage = "Укажи корректный хост и порт от 1 до 65535.";
            return;
        }

        config ??= new ProxyConfig { Enabled = false };
        IsBusy = true;
        try
        {
            await _settings.SaveAsync(config);
            HasError = false;
            var kindLabel = config.Kind == ProxyKind.Socks5 ? "SOCKS5" : "HTTP";
            StatusMessage = config.Enabled
                ? $"Прокси включён: {kindLabel} {config.Host}:{config.Port}. Переподключись к серверу — контент скачается через него."
                : "Прокси выключен. Загрузка идёт напрямую.";
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Не удалось сохранить прокси: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        if (IsBusy) return;

        var config = BuildConfig();
        if (config == null || !config.IsComplete)
        {
            HasError = true;
            StatusMessage = "Сначала укажи корректный хост и порт.";
            return;
        }

        IsBusy = true;
        HasError = false;
        StatusMessage = "Проверяем прокси…";
        try
        {
            using var handler = LauncherHttp.CreateHandler(config.CreateProxy());
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(LauncherHttp.UserAgent);
            var ip = (await client.GetStringAsync("https://api.ipify.org")).Trim();
            StatusMessage = $"Прокси работает. Внешний IP: {ip}";
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Прокси не ответил: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ClearAsync()
    {
        IsEnabled = false;
        SelectedKind = "HTTP";
        Host = "";
        Port = "8080";
        Username = "";
        Password = "";
        await ApplyAsync();
    }

    private ProxyConfig? BuildConfig()
    {
        if (!int.TryParse(Port.Trim(), out var port) || port is < 1 or > 65535)
            return null;

        return new ProxyConfig
        {
            Enabled = IsEnabled,
            Kind = SelectedKind == "SOCKS5" ? ProxyKind.Socks5 : ProxyKind.Http,
            Host = Host.Trim(),
            Port = port,
            Username = Username.Trim(),
            Password = Password
        };
    }
}