namespace AsistenteAyuntamiento.Application.Common.Interfaces;

/// <summary>
/// Where the LLM cache keeps its entries (<c>LlmCache</c> decides what is cached and measures it). The
/// implementation lives in Infrastructure; it may add a distributed level.
/// </summary>
public interface ILlmCacheStore
{
    /// <summary>
    /// Returns the entry of <paramref name="key"/>, or makes it with <paramref name="factory"/> and keeps it for
    /// <paramref name="lifetime"/>. Concurrent callers of one key run the factory once; when it throws, nothing is kept.
    /// </summary>
    ValueTask<T> GetOrCreateAsync<T>(string key, TimeSpan lifetime, Func<CancellationToken, ValueTask<T>> factory, CancellationToken cancellationToken = default);
}
