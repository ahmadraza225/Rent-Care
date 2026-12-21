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
}

/// <summary>
/// Thin typed wrapper over HttpClient: attaches the bearer token, refreshes once on 401,
/// and turns RFC 7807 problem details into RentCareException so UI error handling is identical in demo and API modes.
/// </summary>
public sealed class ApiClient(HttpClient http, ApiSessionStore sessions)
{
    public Func<Task<bool>>? RefreshHandler { get; set; }

    public Task<T> GetAsync<T>(string url, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Get, url, null, ct);
    public Task<T> PostAsync<T>(string url, object? body, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Post, url, body, ct);
    public Task<T> PutAsync<T>(string url, object? body, CancellationToken ct = default) => SendAsync<T>(HttpMethod.Put, url, body, ct);
    public Task PostAsync(string url, object? body, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Post, url, body, ct, expectBody: false);
    public Task PutAsync(string url, object? body, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Put, url, body, ct, expectBody: false);
    public Task DeleteAsync(string url, CancellationToken ct = default) => SendAsync<object?>(HttpMethod.Delete, url, null, ct, expectBody: false);

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct, bool expectBody = true, bool retried = false)
    {
        using var request = new HttpRequestMessage(method, url);
        if (sessions.Session is { } s) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: RentCareJson.Options);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new RentCareException($"Can't reach the RentCare server. Check your connection and try again. ({ex.Message})", "network_error", 503);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized && !retried && RefreshHandler is not null && sessions.Session is not null && await RefreshHandler())
                return await SendAsync<T>(method, url, body, ct, expectBody, retried: true);

            if (!response.IsSuccessStatusCode) throw await ToExceptionAsync(response, ct);
            if (!expectBody || response.StatusCode == HttpStatusCode.NoContent) return default!;
            return (await response.Content.ReadFromJsonAsync<T>(RentCareJson.Options, ct))!;
        }
    }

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
