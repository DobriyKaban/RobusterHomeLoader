using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Core;
using Robuster.Core.Proxy;

namespace Robuster.App.ViewModels;

public sealed record ProxyPreset(string Name, string Kind, string Host, int Port);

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

    /// <summary>Public proxies verified reachable at build time; apply to downloads only (auth bypasses proxy).</summary>
    public IReadOnlyList<ProxyPreset> Presets { get; } =
    [
        new("Готовый HTTP #1", "HTTP", "51.49.207.39", 3128),
        new("Готовый HTTP #2", "HTTP", "20.98.234.24", 8080),
        new("Готовый HTTP #3", "HTTP", "50.238.106.26", 3128),
        new("Готовый HTTP #4", "HTTP", "195.158.8.123", 3128)
    ];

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
            using var handler = LauncherHttp.CreateHandler(config.AsHttpProxy(), () => config.AsSocks5());
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(LauncherHttp.UserAgent);

            // Test the real download target (engine CDN), not ipify: shared public proxies
            // often get rate-limited (429) on ipify even when downloads work fine.
            using var response = await client.GetAsync(
                "https://robust-builds.cdn.spacestation14.com/manifest.json",
                HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            // The auth host is the one providers tend to poison in DNS, and it is the one the game
            // client needs in order to let you in. Reachability of the CDN alone is not enough.
            var authNote = "";
            try
            {
                using var authProbe = await client.GetAsync(
                    "https://auth.spacestation14.com/api/auth/ping",
                    HttpCompletionOption.ResponseHeadersRead);
                authNote = $" Авторизация: HTTP {(int)authProbe.StatusCode} (хост разрешается)";
            }
            catch (Exception ex)
            {
                HasError = true;
                var inner = ex.InnerException?.Message ?? ex.Message;
                authNote = $" Авторизация НЕДОСТУПНА через этот прокси: {inner}";
            }

            var ipNote = "";
            try
            {
                // A separate handler: disposing an HttpClient disposes the handler it was given,
                // and the probe must not tear down the one the CDN checks share.
                using var ipClient = new HttpClient(LauncherHttp.CreateHandler(config.AsHttpProxy(), () => config.AsSocks5()))
                { Timeout = TimeSpan.FromSeconds(8) };
                ipNote = " Внешний IP: " + (await ipClient.GetStringAsync("https://api.ipify.org")).Trim();
            }
            catch
            {
                // ipify may rate-limit shared proxies; CDN reachability is what matters.
            }

            StatusMessage = HasError
                ? $"CDN движка доступен, но {authNote}".Trim()
                : $"Прокси работает: CDN движка доступен.{authNote}{ipNote}";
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
    private void ApplyPreset(ProxyPreset? preset)
    {
        if (preset == null) return;
        SelectedKind = preset.Kind;
        Host = preset.Host;
        Port = preset.Port.ToString();
        Username = "";
        Password = "";
        IsEnabled = true;
        HasError = false;
        StatusMessage = $"Подставлен {preset.Name} ({preset.Host}:{preset.Port}). Нажми «Применить», затем «Проверить».";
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