using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using RentCare.Application.Interfaces;

namespace RentCare.Infrastructure.Caching;

/// <summary>
/// IMemoryCache-backed cache with prefix invalidation. On the API this can be swapped for a
/// distributed cache (Redis) implementing the same interface.
/// </summary>
public sealed class MemoryCacheService(IMemoryCache cache) : ICacheService
{
    private readonly ConcurrentDictionary<string, byte> _keys = new();
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    public async Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        if (cache.TryGetValue(key, out T? cached) && cached is not null) return cached;
        var value = await factory(ct);
        cache.Set(key, value, ttl ?? DefaultTtl);
        _keys[key] = 0;
        return value;
    }

    public void Remove(string key)
    {
        cache.Remove(key);
        _keys.TryRemove(key, out _);
    }

    public void RemoveByPrefix(string prefix)
    {
        foreach (var key in _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
            Remove(key);
    }
}

/// <summary>Decorator that caches read-heavy property queries (Decorator pattern keeps caching out of business logic).</summary>
public sealed class CachedPropertyService(IPropertyService inner, ICacheService cache) : IPropertyService
{
    public Task<IReadOnlyList<Application.Contracts.PropertyDto>> GetAllAsync(string? search = null, CancellationToken ct = default) =>
        cache.GetOrCreateAsync(CacheKeys.PropertyList(search), c => inner.GetAllAsync(search, c), TimeSpan.FromMinutes(2), ct);

    public Task<Application.Contracts.PropertyDto> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        cache.GetOrCreateAsync(CacheKeys.Property(id), c => inner.GetByIdAsync(id, c), TimeSpan.FromMinutes(2), ct);

    public async Task<Application.Contracts.PropertyDto> CreateAsync(Application.Contracts.PropertyUpsertRequest request, CancellationToken ct = default)
    { var r = await inner.CreateAsync(request, ct); cache.RemoveByPrefix(CacheKeys.Properties); return r; }

    public async Task<Application.Contracts.PropertyDto> UpdateAsync(Guid id, Application.Contracts.PropertyUpsertRequest request, CancellationToken ct = default)
    { var r = await inner.UpdateAsync(id, request, ct); cache.RemoveByPrefix(CacheKeys.Properties); return r; }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    { await inner.DeleteAsync(id, ct); cache.RemoveByPrefix(CacheKeys.Properties); }
}
