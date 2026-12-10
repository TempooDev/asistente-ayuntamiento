using System.Collections.Concurrent;
using AsistenteAyuntamiento.Application.Common.Interfaces;

namespace AsistenteAyuntamiento.Application.Tests.Features.Caching;

/// <summary>A dictionary-backed <see cref="ILlmCacheStore"/>: entries never expire and a failed factory leaves nothing.</summary>
internal sealed class InMemoryLlmCacheStore : ILlmCacheStore
{
    private readonly ConcurrentDictionary<string, object?> _entries = new();

    public async ValueTask<T> GetOrCreateAsync<T>(string key, TimeSpan lifetime, Func<CancellationToken, ValueTask<T>> factory, CancellationToken cancellationToken = default)
    {
        if (_entries.TryGetValue(key, out var cached))
        {
            return (T)cached!;
        }

        var value = await factory(cancellationToken);
        _entries[key] = value;
        return value;
    }
}
