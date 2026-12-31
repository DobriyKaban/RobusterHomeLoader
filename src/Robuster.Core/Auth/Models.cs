using System.Text.Json.Serialization;

namespace Robuster.Core.Auth;

public enum AccountStatus
{
    Available,
    NeedReauth,
    Guest
}

public record Account(
    Guid UserId,
    string Username,
    string Token,
    DateTimeOffset TokenExpires,
    DateTimeOffset CreatedAt,
    bool IsActive = false,
    bool IsGuest = false,
    string? SavedPassword = null,
    string? DisplayToken = null,
    string? ModernHwid = null,
    string? LegacyHwid = null)
{
    public AccountStatus Status
    {
        get
        {
            if (IsGuest) return AccountStatus.Guest;
            if (DateTimeOffset.UtcNow >= TokenExpires) return AccountStatus.NeedReauth;
            return AccountStatus.Available;
        }
    }

    public string TypeDisplay => IsGuest ? "Guest Account" : "Official Account";
    public string ActiveStatusDisplay => IsActive ? "Active" : "Activate";
    public string TokenDisplay => DisplayToken ?? (string.IsNullOrEmpty(Token) ? "—" : Token.Length > 20 ? Token[..20] + "…" : Token);
    public string TokenStatusDisplay => Status switch
    {
        AccountStatus.Available => "Токен действителен",
        AccountStatus.NeedReauth => "Требуется повторный вход",
        AccountStatus.Guest => "Локальный профиль",
        _ => "Неизвестно"
    };
    public bool HasSavedPassword => !string.IsNullOrEmpty(SavedPassword);
}

public record AuthenticateRequest(
    [property: JsonPropertyName("userName")] string? UserName,
    [property: JsonPropertyName("password")] string Password,
    [property: JsonPropertyName("userId")] Guid? UserId = null,
    [property: JsonPropertyName("tfaCode")] string? TfaCode = null
)
{
    public AuthenticateRequest(string username, string password) : this(username, password, null, null) { }
    public AuthenticateRequest(Guid userId, string password) : this(null, password, userId, null) { }
}

public record AuthenticateResponse(
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("userId")] Guid UserId,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("expireTime")] DateTimeOffset ExpireTime
);

public record RefreshRequest(
    [property: JsonPropertyName("token")] string Token
);

public record RefreshResponse(
    [property: JsonPropertyName("expireTime")] DateTimeOffset ExpireTime,
    [property: JsonPropertyName("newToken")] string NewToken
);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuthenticateDenyResponseCode
{
    None = 0,
    InvalidCredentials = 1,
    AccountUnconfirmed = 2,
    TfaRequired = 3,
    TfaInvalid = 4,
    AccountLocked = 5,
    UnknownError = -1
}

public record AuthenticateDenyResponse(
    [property: JsonPropertyName("errors")] string[] Errors,
    [property: JsonPropertyName("code")] AuthenticateDenyResponseCode Code
);

public record AuthenticateResult(
    bool Success,
    Account? Account = null,
    string? ErrorMessage = null,
    AuthenticateDenyResponseCode? ErrorCode = null
);
