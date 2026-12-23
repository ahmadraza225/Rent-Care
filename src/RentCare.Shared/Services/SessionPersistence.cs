using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;

namespace RentCare.Shared.Services;

/// <summary>Where the host keeps the signed-in session between app restarts.</summary>
public interface ISessionStore
{
    /// <summary>"Keep me signed in": false forgets the session when the browser tab closes.</summary>
    bool Remember { get; set; }
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
    Task RemoveAsync(string key);
}

/// <summary>
/// Browser implementation. Every tab keeps its own session, so a manager and a tenant can be open side by side;
/// "Keep me signed in" also remembers the latest one for new tabs. MAUI uses SecureStorage instead.
/// </summary>
public sealed class BrowserSessionStore(IJSRuntime js) : ISessionStore
{
    public bool Remember { get; set; } = true;

    public async Task<string?> GetAsync(string key)
    {
        var tab = await js.InvokeAsync<string?>("sessionStorage.getItem", key);
        var saved = await js.InvokeAsync<string?>("localStorage.getItem", key);
        if (string.IsNullOrEmpty(tab)) return saved;
        Remember = tab == saved;
        return tab;
    }

    public async Task SetAsync(string key, string value)
    {
        await js.InvokeVoidAsync("sessionStorage.setItem", key, value);
        if (Remember) await js.InvokeVoidAsync("localStorage.setItem", key, value);
    }

    public async Task RemoveAsync(string key)
    {
        await js.InvokeVoidAsync("sessionStorage.removeItem", key);
        await js.InvokeVoidAsync("localStorage.removeItem", key);
    }
}

/// <summary>Saves the auth session whenever it changes and restores it on startup.</summary>
public sealed class SessionPersistence(IAuthService auth, ISessionStore store)
{
    private const string Key = "rentcare.session";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public bool Remember { set => store.Remember = value; }

    public async Task InitializeAsync()
    {
        try
        {
            if (await store.GetAsync(Key) is { Length: > 0 } json && JsonSerializer.Deserialize<AuthSession>(json, Json) is { } session)
            {
                if (!await auth.RestoreAsync(session)) await store.RemoveAsync(Key);
            }
        }
        catch (Exception) { /* corrupted or unavailable storage: start signed out */ }
        auth.AuthStateChanged += () => _ = SaveAsync();
    }

    /// <summary>Await this before leaving the page, otherwise the next page may not find the session.</summary>
    public async Task SaveAsync()
    {
        try
        {
            if (auth.Session is { } s) await store.SetAsync(Key, JsonSerializer.Serialize(s, Json));
            else await store.RemoveAsync(Key);
        }
        catch (Exception) { /* best effort */ }
    }
}
