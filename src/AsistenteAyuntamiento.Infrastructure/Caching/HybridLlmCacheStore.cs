using AsistenteAyuntamiento.Application.Common.Interfaces;
using Microsoft.Extensions.Caching.Hybrid;

namespace AsistenteAyuntamiento.Infrastructure.Caching;

/// <summary>
/// <see cref="ILlmCacheStore"/> over <see cref="HybridCache"/>: in memory per process, plus a distributed level when
/// the host registers an <c>IDistributedCache</c> (the entries are then shared between API replicas).
/// </summary>
public sealed class HybridLlmCacheStore(HybridCache cache) : ILlmCacheStore
{
    public ValueTask<T> GetOrCreateAsync<T>(string key, TimeSpan lifetime, Func<CancellationToken, ValueTask<T>> factory, CancellationToken cancellationToken = default) =>
        cache.GetOrCreateAsync(
            key,
            factory,
            new HybridCacheEntryOptions { Expiration = lifetime, LocalCacheExpiration = lifetime },
            cancellationToken: cancellationToken);
}
