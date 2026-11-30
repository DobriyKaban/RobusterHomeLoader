using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Robuster.Core.Auth;
using Robuster.Core.Storage;
using Serilog;

namespace Robuster.App.ViewModels;

public sealed class AccountItemViewModel
{
    public required int Number { get; init; }
    public required Account Account { get; init; }
}

public partial class AccountsViewModel : ViewModelBase
{
    private readonly AuthApiClient _authApi;
    private readonly AccountRepository _accountRepo;
    private readonly Action<Account?> _onAccountChanged;
    private readonly ILogger _logger = Log.ForContext<AccountsViewModel>();

    [ObservableProperty] private string _usernameInput = "";
    [ObservableProperty] private string _passwordInput = "";
    [ObservableProperty] private string _tfaCodeInput = "";
    [ObservableProperty] private bool _isTfaRequired;
    [ObservableProperty] private string _guestUsernameInput = "SpaceCadet";
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private string? _successMessage;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LoginButtonText))] private bool _isLoggingIn;
    [ObservableProperty] private ObservableCollection<AccountItemViewModel> _savedAccounts = [];
    [ObservableProperty] private Account? _activeAccount;
    [ObservableProperty] private Account? _pendingDeleteAccount;
    [ObservableProperty] private bool _isPasswordVisible;
    public string LoginButtonText => IsLoggingIn ? "Входим…" : "Войти";

    public AccountsViewModel(AuthApiClient authApi, AccountRepository accountRepo, Action<Account?> onAccountChanged)
    {
        _authApi = authApi;
        _accountRepo = accountRepo;
        _onAccountChanged = onAccountChanged;
        _ = ReloadAccountsAsync();
    }

    [RelayCommand]
    public async Task ReloadAccountsAsync()
    {
        var accounts = await _accountRepo.GetAllAccountsAsync();
        var numbers = accounts
            .OrderBy(a => a.CreatedAt)
            .Select((a, i) => (a.UserId, Number: i + 1))
            .ToDictionary(entry => entry.UserId, entry => entry.Number);
        SavedAccounts = new ObservableCollection<AccountItemViewModel>(
            accounts.Select(a => new AccountItemViewModel { Number = numbers[a.UserId], Account = a }));
        ActiveAccount = await _accountRepo.GetActiveAccountAsync();
    }

    [RelayCommand]
    public void TogglePasswordVisibility() => IsPasswordVisible = !IsPasswordVisible;

    [RelayCommand]
    public async Task LoginAsync()
    {
        if (IsLoggingIn) return;
        SuccessMessage = null;
        if (string.IsNullOrWhiteSpace(UsernameInput) || string.IsNullOrWhiteSpace(PasswordInput))
        {
            ErrorMessage = "Введите имя пользователя или почту и пароль.";
            return;
        }
        if (IsTfaRequired && (TfaCodeInput.Length != 6 || !TfaCodeInput.All(char.IsDigit)))
        {
            ErrorMessage = "Введите шестизначный код из приложения авторизации.";
            return;
        }
        IsLoggingIn = true;
        ErrorMessage = null;
        try
        {
            var code = string.IsNullOrWhiteSpace(TfaCodeInput) ? null : TfaCodeInput.Trim();
            var result = await _authApi.AuthenticateAsync(UsernameInput.Trim(), PasswordInput, code);
            if (!result.Success || result.Account == null)
            {
                if (result.ErrorCode == AuthenticateDenyResponseCode.TfaRequired)
                {
                    IsTfaRequired = true;
                    ErrorMessage = "Введите код двухфакторной авторизации из вашего приложения.";
                    return;
                }
                ErrorMessage = result.ErrorCode switch
                {
                    AuthenticateDenyResponseCode.InvalidCredentials => "Неверное имя пользователя или пароль.",
                    AuthenticateDenyResponseCode.AccountUnconfirmed => "Подтвердите почту, указанную при регистрации.",
                    AuthenticateDenyResponseCode.TfaInvalid => "Код авторизации неверен или устарел. Введите новый код.",
                    AuthenticateDenyResponseCode.AccountLocked => "Аккаунт заблокирован. Обратитесь в поддержку SS14.",
                    _ => result.ErrorMessage ?? "Не удалось войти в аккаунт. Повторите попытку."
                };
                return;
            }

            // Сохраняем пароль для авто-перелогина
            var account = result.Account;
            if (!string.IsNullOrWhiteSpace(PasswordInput))
                account = account with { SavedPassword = PasswordInput, IsActive = true };

            IsTfaRequired = false;
            TfaCodeInput = "";
            PasswordInput = "";
            await _accountRepo.SaveAccountAsync(account);
            await ReloadAccountsAsync();
            _onAccountChanged(ActiveAccount);
            SuccessMessage = $"Вы вошли как {account.Username}.";
            _logger.Information("User logged in successfully: {Username}", account.Username);
        }
        catch (Exception ex) { ErrorMessage = $"Не удалось войти: {ex.Message}"; }
        finally { IsLoggingIn = false; }
    }

    [RelayCommand]
    public async Task LoginAsGuestAsync()
    {
        ErrorMessage = null;
        SuccessMessage = null;
        try
        {
            var name = string.IsNullOrWhiteSpace(GuestUsernameInput) ? "SpaceCadet" : GuestUsernameInput.Trim();
            var account = new Account(Guid.NewGuid(), name, "", DateTimeOffset.UtcNow.AddYears(10), DateTimeOffset.UtcNow, true, true);
            await _accountRepo.SaveAccountAsync(account);
            await ReloadAccountsAsync();
            _onAccountChanged(ActiveAccount);
            SuccessMessage = $"Локальный профиль {name} создан.";
        }
        catch (Exception ex) { ErrorMessage = $"Не удалось сохранить профиль: {ex.Message}"; }
    }

    [RelayCommand]
    public async Task SelectAccountAsync(Account? account)
    {
        if (account == null) return;
        ErrorMessage = null;
        try
        {
            await _accountRepo.SetActiveAccountAsync(account.UserId);
            await ReloadAccountsAsync();
            _onAccountChanged(ActiveAccount);
            SuccessMessage = $"Выбран профиль {account.Username}.";
        }
        catch (Exception ex) { ErrorMessage = $"Не удалось выбрать профиль: {ex.Message}"; }
    }

    [RelayCommand]
    public void DeleteAccount(Account? account) => PendingDeleteAccount = account;

    [RelayCommand]
    public void CancelDeleteAccount() => PendingDeleteAccount = null;

    [RelayCommand]
    public async Task ConfirmDeleteAccountAsync()
    {
        var account = PendingDeleteAccount;
        if (account == null) return;
        ErrorMessage = null;
        try
        {
            await _accountRepo.DeleteAccountAsync(account.UserId);
            PendingDeleteAccount = null;
            await ReloadAccountsAsync();
            _onAccountChanged(ActiveAccount);
            SuccessMessage = $"Профиль {account.Username} удалён из лаунчера.";
        }
        catch (Exception ex) { ErrorMessage = $"Не удалось удалить профиль: {ex.Message}"; }
    }
}
