using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Core.Hub;

namespace Robuster.App.ViewModels;

public partial class DirectConnectViewModel : ViewModelBase
{
    private readonly HubApiClient _hubApi;
    private readonly Action<string> _onConnect;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanConnect))] private string _serverAddress = "";
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanConnect), nameof(StatusIcon))] private bool _isChecking;
    [ObservableProperty] private int _pingMs = -1;
    [ObservableProperty] private ServerInfo? _queriedInfo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusIcon))] private bool _hasError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusIcon))] private bool _isServerOnline;

    public bool CanCheck => !IsChecking && !string.IsNullOrWhiteSpace(ServerAddress);
    public bool CanConnect => CanCheck;
    public string StatusIcon => IsChecking ? "refresh" : HasError ? "alert" : IsServerOnline ? "check" : "info";

    public DirectConnectViewModel(HubApiClient hubApi, Action<string> onConnect)
    {
        _hubApi = hubApi;
        _onConnect = onConnect;
    }

    partial void OnServerAddressChanged(string value)
    {
        StatusMessage = null;
        HasError = false;
        IsServerOnline = false;
        QueriedInfo = null;
        PingMs = -1;
    }

    [RelayCommand]
    public void UseLocalhost() => ServerAddress = "ss14://localhost:1212";

    private string? GetValidAddress()
    {
        try
        {
            var address = ServerAddress.Trim();
            var uri = HubApiClient.ParseSs14ToHttp(address);
            if (uri != null && !string.IsNullOrWhiteSpace(uri.Host) && uri.Scheme is "http" or "https") return address;
        }
        catch (UriFormatException) { }
        catch (ArgumentException) { }
        HasError = true;
        StatusMessage = "Введите адрес вида ss14://station.example:1212 или IP-адрес с портом.";
        return null;
    }

    [RelayCommand]
    public async Task CheckServerAsync()
    {
        if (!CanCheck) return;
        var address = GetValidAddress();
        if (address == null) return;
        IsChecking = true;
        HasError = false;
        IsServerOnline = false;
        StatusMessage = "Проверяем подключение…";
        PingMs = -1;
        QueriedInfo = null;
        try
        {
            var (info, ping) = await _hubApi.QueryServerInfoAsync(address);
            if (!string.Equals(ServerAddress.Trim(), address, StringComparison.Ordinal)) return;
            if (info != null)
            {
                QueriedInfo = info;
                PingMs = ping;
                IsServerOnline = true;
                StatusMessage = $"Сервер ответил за {ping} мс. Движок: {info.Build?.EngineVersion ?? "не указан"}.";
            }
            else
            {
                HasError = true;
                StatusMessage = "Сервер не ответил. Проверьте адрес, порт и доступность сервера.";
            }
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"Не удалось проверить сервер: {ex.Message}";
        }
        finally { IsChecking = false; }
    }

    [RelayCommand]
    public void Connect()
    {
        if (!CanConnect) return;
        var address = GetValidAddress();
        if (address != null) _onConnect(address);
    }
}
