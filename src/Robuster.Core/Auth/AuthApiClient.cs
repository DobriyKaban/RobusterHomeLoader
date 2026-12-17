using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Serilog;

namespace Robuster.Core.Auth;

public class AuthApiClient(HttpClient? httpClient = null)
{
    private readonly HttpClient _httpClient = httpClient ?? LauncherHttp.CreateClient(Constants.RequestTimeout);
    private readonly ILogger _logger = Log.ForContext<AuthApiClient>();

    public async Task<AuthenticateResult> AuthenticateAsync(
        string usernameOrEmail,
        string password,
        string? tfaCode = null,
        CancellationToken cancellationToken = default)
    {
        var request = new AuthenticateRequest(usernameOrEmail, password, null, tfaCode);

        foreach (var baseUrl in Constants.AuthUrls)
        {
            try
            {
                var url = $"{baseUrl.TrimEnd('/')}/api/auth/authenticate";
                _logger.Information("Attempting authentication against {Url}", url);

                using var response = await _httpClient.PostAsJsonAsync(url, request, LauncherHttp.JsonOptions, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    var data = await response.Content.ReadFromJsonAsync<AuthenticateResponse>(LauncherHttp.JsonOptions, cancellationToken);
                    if (data == null)
                        return new AuthenticateResult(false, ErrorMessage: "Empty response from auth server.");

                    var account = new Account(
                        data.UserId, data.Username, data.Token, data.ExpireTime,
                        DateTimeOffset.UtcNow, IsActive: true, IsGuest: false);

                    _logger.Information("Successfully authenticated user {Username} ({UserId})", account.Username, account.UserId);
                    return new AuthenticateResult(true, Account: account);
                }

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
                    return await DenyResult(response, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Warning(ex, "Failed to connect to auth server {BaseUrl}, trying next fallback...", baseUrl);
            }
        }

        return new AuthenticateResult(false, ErrorMessage: "Failed to connect to any authentication server.");
    }

    private async Task<AuthenticateResult> DenyResult(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var errorData = await response.Content.ReadFromJsonAsync<AuthenticateDenyResponse>(LauncherHttp.JsonOptions, cancellationToken);
        var message = errorData is { Errors.Length: > 0 }
            ? string.Join(", ", errorData.Errors)
            : errorData?.Code == AuthenticateDenyResponseCode.TfaRequired
                ? "Two-factor authentication code required."
                : "Invalid username or password.";

        _logger.Warning("Authentication denied ({Code}): {Message}", errorData?.Code, message);
        return new AuthenticateResult(false, ErrorMessage: message, ErrorCode: errorData?.Code);
    }

    public async Task<AuthenticateResult> RefreshTokenAsync(Account existingAccount, CancellationToken cancellationToken = default)
    {
        var request = new RefreshRequest(existingAccount.Token);
        HttpStatusCode? rejected = null;

        foreach (var baseUrl in Constants.AuthUrls)
        {
            try
            {
                var url = $"{baseUrl.TrimEnd('/')}/api/auth/refresh";
                using var response = await _httpClient.PostAsJsonAsync(url, request, LauncherHttp.JsonOptions, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    // This must never be swallowed. A rejection here is exactly what produces
                    // "401 (Unauthorized)" inside the game handshake a minute later, and the
                    // official launcher reports the same condition openly:
                    // "Got unauthorized while trying to refresh token. Guess it expired."
                    // A rejection outranks any later status: with several auth URLs the 401 from
                    // the primary host must not be overwritten by a 500 from a fallback, because
                    // the 401 is the verdict that decides whether the launch is aborted.
                    if (rejected is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
                        rejected = response.StatusCode;
                    _logger.Warning(
                        "Token refresh at {BaseUrl} answered {Status} {Reason}: {Detail}",
                        baseUrl, (int)response.StatusCode, response.StatusCode, await ReadErrorAsync(response, cancellationToken));
                    continue;
                }

                var data = await response.Content.ReadFromJsonAsync<RefreshResponse>(LauncherHttp.JsonOptions, cancellationToken);
                if (data == null) continue;

                var account = existingAccount with { Token = data.NewToken, TokenExpires = data.ExpireTime, IsActive = true };
                _logger.Information("Successfully refreshed token for user {Username}", account.Username);
                return new AuthenticateResult(true, Account: account);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Warning(ex, "Failed to refresh token at {BaseUrl}", baseUrl);
            }
        }

        return rejected is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? new AuthenticateResult(false,
                ErrorMessage: "Сервер авторизации отверг токен (401). Он уже использован другим лаунчером — нужен повторный вход.",
                TokenRejected: true)
            : new AuthenticateResult(false, ErrorMessage: "Failed to refresh authentication token.");
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(body)) return "<пусто>";
            return body.Length <= 400 ? body : body[..400] + "…";
        }
        catch (Exception ex)
        {
            return $"<не удалось прочитать ответ: {ex.Message}>";
        }
    }

    public async Task<bool> CheckTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        foreach (var baseUrl in Constants.AuthUrls)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/api/auth/ping");
                request.Headers.Authorization = new AuthenticationHeaderValue("SS14Auth", token);

                using var response = await _httpClient.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode) return true;
                if (response.StatusCode == HttpStatusCode.Unauthorized) return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Warning(ex, "Failed to check token at {BaseUrl}", baseUrl);
            }
        }

        return false;
    }
}
