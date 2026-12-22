using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RentCare.Application.Common;
using RentCare.Infrastructure.Server.Background;

namespace RentCare.Infrastructure.Server.Supabase;

/// <summary>Server-side client for Supabase Auth (GoTrue). Uses the service key, so it must never run in a browser.</summary>
public sealed class SupabaseAuthClient(HttpClient http, SupabaseOptions options, ILogger<SupabaseAuthClient> logger)
{
    public sealed record AuthUser([property: JsonPropertyName("id")] Guid Id, [property: JsonPropertyName("email")] string? Email);

    public sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("user")] AuthUser User);

    public async Task<TokenResponse> SignInAsync(string email, string password, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Post, "token?grant_type=password", new { email, password }, null, ct);
        if (res.StatusCode == HttpStatusCode.BadRequest)
            throw new RentCareException("The email or password is incorrect.", "invalid_credentials", 401);
        return await ReadAsync<TokenResponse>(res, ct);
    }

    public async Task<TokenResponse> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Post, "token?grant_type=refresh_token", new { refresh_token = refreshToken }, null, ct);
        if ((int)res.StatusCode is >= 400 and < 429) throw new UnauthenticatedException("Session expired. Please sign in again.");
        return await ReadAsync<TokenResponse>(res, ct);
    }

    public async Task SendRecoveryAsync(string email, string redirectTo, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Post, $"recover?redirect_to={Uri.EscapeDataString(redirectTo)}", new { email }, null, ct);
        // Never reveal whether the address exists; problems are visible in the server log.
        if (!res.IsSuccessStatusCode) logger.LogWarning("Supabase password recovery returned {Status}", (int)res.StatusCode);
    }

    /// <summary>Sets a new password with the short-lived access token from a recovery link.</summary>
    public async Task UpdatePasswordAsync(string userAccessToken, string password, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Put, "user", new { password }, userAccessToken, ct);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new RentCareException("This reset link has expired. Request a new one.", "link_expired", 400);
        if (res.StatusCode == HttpStatusCode.UnprocessableEntity)
            throw new RentCareException("Choose a stronger password that you have not used before.", "weak_password", 422);
        await ReadAsync<AuthUser>(res, ct);
    }

    public async Task SignOutAsync(string userAccessToken, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Post, "logout?scope=local", null, userAccessToken, ct);
    }

    public async Task CreateUserAsync(Guid id, string email, string password, string fullName, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Post, "admin/users",
            new { id, email, password, email_confirm = true, user_metadata = new { full_name = fullName } }, null, ct);
        if (res.StatusCode is HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict)
        {
            logger.LogWarning("Supabase refused to create a user: {Body}", await res.Content.ReadAsStringAsync(ct));
            throw new RentCareException("This account could not be created. The email may already be registered, or the password is too weak.", "email_taken", 409);
        }
        var created = await ReadAsync<AuthUser>(res, ct);
        if (created.Id == id) return;
        await DeleteUserAsync(created.Id, ct);
        throw new InvalidOperationException("Supabase Auth ignored the requested user id.");
    }

    public async Task<bool> UserExistsAsync(Guid id, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Get, $"admin/users/{id}", null, null, ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return false;
        await ReadAsync<AuthUser>(res, ct);
        return true;
    }

    public async Task UpdateUserAsync(Guid id, object changes, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Put, $"admin/users/{id}", changes, null, ct);
        if (res.StatusCode is HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict)
            throw new RentCareException("An account with this email already exists.", "email_taken", 409);
        await ReadAsync<AuthUser>(res, ct);
    }

    public async Task DeleteUserAsync(Guid id, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Delete, $"admin/users/{id}", null, null, ct);
        if (!res.IsSuccessStatusCode) logger.LogError("Could not remove auth user {UserId}: {Status}", id, (int)res.StatusCode);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, string? userToken, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, $"{options.Url!.TrimEnd('/')}/auth/v1/{path}");
        req.Headers.Add("apikey", options.ServiceRoleKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken ?? options.ServiceRoleKey);
        if (body is not null) req.Content = JsonContent.Create(body);
        return await http.SendAsync(req, ct);
    }

    private async Task<T> ReadAsync<T>(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.StatusCode == HttpStatusCode.TooManyRequests)
            throw new RentCareException("Too many attempts. Wait a minute and try again.", "rate_limited", 429);
        if (!res.IsSuccessStatusCode)
        {
            logger.LogError("Supabase Auth returned {Status}: {Body}", (int)res.StatusCode, await res.Content.ReadAsStringAsync(ct));
            throw new RentCareException("The sign-in service is unavailable. Please try again.", "auth_unavailable", 502);
        }
        return await res.Content.ReadFromJsonAsync<T>(ct) ?? throw new JsonException("Empty response from Supabase Auth.");
    }
}
