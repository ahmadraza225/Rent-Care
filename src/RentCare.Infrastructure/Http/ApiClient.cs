using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RentCare.Application.Common;
using RentCare.Application.Contracts;

namespace RentCare.Infrastructure.Http;

public static class RentCareJson
{
    /// <summary>JSON settings shared by RentCare.Api and the HTTP clients (camelCase, enums as strings).</summary>
    public static readonly JsonSerializerOptions Options = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions o)
    {
        o.Converters.Add(new JsonStringEnumConverter());
        o.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        return o;
    }
}

/// <summary>Holds the current access/refresh tokens for HTTP calls.</summary>
public sealed class ApiSessionStore
{
    public AuthSession? Session { get; set; }
    /// <summary>Returns a token that is still valid, renewing the session first when it is about to expire.</summary>
    public Func<Task<string?>>? FreshToken { get; set; }
}

/// <summary>
/// Thin typed wrapper over HttpClient: attaches the bearer token, refreshes once on 401,
/// and turns RFC 7807 problem details into RentCareException so UI error handling is identical in demo and API modes.
/// </summary>
public sealed class ApiClient(HttpClient http, ApiSessionStore sessions, ServerActivity activity)
{
    /// <summary>Renews the session after the given token was refused. False means the user has to sign in again.</summary>
    public Func<string, Task<bool>>? RefreshHandler { get; set; }

    public Task<T> GetAsync<T>(string url, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Get, url, null, ct);
    public Task<T> PostAsync<T>(string url, object? body, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Post, url, body, ct);
    public Task<T> PutAsync<T>(string url, object? body, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Put, url, body, ct);
    public Task PostAsync(string url, object? body, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Post, url, body, ct, expectBody: false);
    public Task PutAsync(string url, object? body, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Put, url, body, ct, expectBody: false);
    public Task DeleteAsync(string url, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Delete, url, null, ct, expectBody: false);

    /// <summary>Calls that work without a session (sign-in, sign-up, renewing the session) or with a specific token.</summary>
    public Task<T> PostPublicAsync<T>(string url, object? body, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Post, url, body, ct, token: "");
    public Task PostWithTokenAsync(string url, string token, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Post, url, null, ct, expectBody: false, token: token);

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct, bool expectBody = true, bool retried = false, string? token = null)
    {
        var bearer = token ?? sessions.Session?.AccessToken;
        using var response = await activity.WatchAsync(SendWithRetryAsync(method, url, body, bearer, ct));

        if (response.StatusCode == HttpStatusCode.Unauthorized && !retried && token is null && bearer is not null && RefreshHandler is not null && await RefreshHandler(bearer))
            return await SendAsync<T>(method, url, body, ct, expectBody, retried: true);
        return await ReadAsync();

        async Task<T> ReadAsync()
        {

            if (!response.IsSuccessStatusCode) throw await ToExceptionAsync(response, ct);
            if (!expectBody || response.StatusCode == HttpStatusCode.NoContent) return default!;
            return (await response.Content.ReadFromJsonAsync<T>(RentCareJson.Options, ct))!;
        }
    }

    /// <summary>
    /// While the host starts the server its proxy answers 502–504 without the request reaching RentCare.
    /// Reads and sign-ins are safe to repeat, so they wait for the server instead of failing.
    /// </summary>
    private async Task<HttpResponseMessage> SendWithRetryAsync(HttpMethod method, string url, object? body, string? bearer, CancellationToken ct)
    {
        var repeatable = method == HttpMethod.Get || url == "api/auth/login";
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, url);
            if (!string.IsNullOrEmpty(bearer)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: RentCareJson.Options);
            try
            {
                var response = await http.SendAsync(request, ct);
                var starting = response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
                               && response.Content.Headers.ContentType?.MediaType != "application/problem+json";
                if (!starting) return response;
                if (!repeatable || attempt >= 8) { response.Dispose(); throw Unreachable(); }
                response.Dispose();
            }
            catch (HttpRequestException) { if (!repeatable || attempt >= 3) throw Unreachable(); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Unreachable(); }
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(attempt * 2, 8)), ct);
        }
    }

    private static RentCareException Unreachable() => new("RentCare can't be reached right now. Check your internet connection and try again.", "network_error", 503);

    private static async Task<Exception> ToExceptionAsync(HttpResponseMessage response, CancellationToken ct)
    {
        ProblemPayload? problem = null;
        try { problem = await response.Content.ReadFromJsonAsync<ProblemPayload>(RentCareJson.Options, ct); } catch (JsonException) { }
        var status = (int)response.StatusCode;
        var message = problem?.Detail ?? problem?.Title ?? response.ReasonPhrase ?? "Request failed.";
        return status switch
        {
            401 => new UnauthenticatedException(message),
            403 => new ForbiddenException(message),
            404 => new RentCareException(message, "not_found", 404),
            422 when problem?.Errors is { Count: > 0 } errors => new ValidationFailedException(errors),
            _ => new RentCareException(message, problem?.Code ?? "http_" + status, status)
        };
    }

    private sealed record ProblemPayload(string? Title, string? Detail, int? Status, string? Code, Dictionary<string, string[]>? Errors);
}
