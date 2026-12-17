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
    string? DisplayToken = null)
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

    /// <summary>
    /// True when this token is close enough to its expiry that it is worth rotating.
    /// </summary>
    /// <remarks>
    /// Rotating is not a free read: the auth server invalidates the token it replaces, so every
    /// refresh kills the previous copy wherever it was handed. Launching used to refresh
    /// unconditionally — four rotations inside fifty seconds, one of them 143 ms after the token was
    /// already handed to a client — and the client only makes its own auth call once the content has
    /// finished preloading, some forty seconds later. It therefore presented a token its own launcher
    /// had already superseded, which is the 401 the server reports mid-handshake. A token minted
    /// thirty days out needs no refresh at all, so the threshold is what keeps a handed-out token
    /// alive long enough to be used.
    /// </remarks>
    public bool NeedsTokenRefresh()
        => !IsGuest
           && !string.IsNullOrEmpty(Token)
           && TokenExpires - DateTimeOffset.UtcNow < Constants.TokenRefreshThreshold;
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
    AuthenticateDenyResponseCode? ErrorCode = null,
    // The auth server answered 401/403 to this token specifically. Unlike a network failure this is
    // a verdict, so the caller can stop instead of spending a download on a connection that the
    // handshake will refuse.
    bool TokenRejected = false
);
