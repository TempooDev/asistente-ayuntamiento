using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using AsistenteAyuntamiento.Application.Common.Interfaces;
using AsistenteAyuntamiento.Application.Features.Chat.Telemetry;
using Microsoft.Extensions.Configuration;

namespace AsistenteAyuntamiento.Application.Features.Caching;

/// <summary>Values of <c>app.cache.layer</c>: which LLM call a cache saves.</summary>
public static class LlmCacheLayers
{
    public const string QueryExpansion = "query_expansion";
}

/// <summary>
/// Cache of deterministic LLM work (today the expansion of a question into search queries). A hit skips the model
/// call; a miss runs it and keeps the result.
/// </summary>
public interface ILlmCache
{
    /// <param name="layer">One of <see cref="LlmCacheLayers"/>: sets the lifetime and labels the hit/miss metric.</param>
    /// <param name="key">Built with <see cref="LlmCacheKey.Create"/>.</param>
    /// <param name="factory">Makes the value on a miss. When it throws nothing is cached.</param>
    ValueTask<T> GetOrCreateAsync<T>(string layer, string key, Func<CancellationToken, ValueTask<T>> factory, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="ILlmCache"/>: the policy (on or off, lifetime per layer) and the hit/miss metric, over an
/// <see cref="ILlmCacheStore"/>.
/// </summary>
/// <remarks>
/// <c>Ai:Cache:Enabled</c> (default true) turns every layer off; <c>Ai:Cache:{Layer}Minutes</c> sets one layer's
/// lifetime (<see cref="DefaultMinutes"/>). Keys are hashes, so a question never appears in a key or a log.
/// </remarks>
public sealed class LlmCache(ILlmCacheStore store, IConfiguration configuration) : ILlmCache
{
    internal const int DefaultMinutes = 360;

    private static readonly Counter<long> Requests = GenAiTelemetry.Meter.CreateCounter<long>(
        GenAiTelemetry.Metrics.CacheRequests, "{request}", "LLM cache lookups, by layer and hit or miss.");

    private readonly bool _enabled = configuration.GetValue("Ai:Cache:Enabled", true);

    public async ValueTask<T> GetOrCreateAsync<T>(string layer, string key, Func<CancellationToken, ValueTask<T>> factory, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
        {
            return await factory(cancellationToken);
        }

        var missed = false;
        var lifetime = TimeSpan.FromMinutes(Math.Max(1, configuration.GetValue($"Ai:Cache:{LayerSetting(layer)}Minutes", DefaultMinutes)));
        var value = await store.GetOrCreateAsync(
            key,
            lifetime,
            async ct =>
            {
                missed = true;
                return await factory(ct);
            },
            cancellationToken);

        // Requests that waited for another caller's factory did not run it either: they count as hits.
        Requests.Add(1, new TagList
        {
            { GenAiTelemetry.Attributes.CacheLayer, layer },
            { GenAiTelemetry.Attributes.CacheResult, missed ? "miss" : "hit" },
        });
        return value;
    }

    /// <summary><c>query_expansion</c> → <c>QueryExpansion</c>, the name used in the configuration.</summary>
    private static string LayerSetting(string layer) =>
        string.Concat(layer.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
}

/// <summary>Builds the keys of <see cref="ILlmCache"/>.</summary>
public static class LlmCacheKey
{
    /// <summary>
    /// <c>{layer}:{SHA-256 of the parts}</c>. Everything that changes the result must be a part (the model, the prompt
    /// template, the input): two inputs that differ in any part never share an entry.
    /// </summary>
    public static string Create(string layer, params string[] parts)
    {
        // The unit separator cannot appear in a part by accident, so ("a", "bc") and ("ab", "c") hash differently.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts)));
        return $"{layer}:{Convert.ToHexString(hash)}";
    }

    /// <summary>
    /// A question as the cache sees it: lower case, one space between words and no opening or closing punctuation, so
    /// "¿Qué ayudas hay?" and "qué  ayudas hay" share an entry. Accents stay: they can change a word.
    /// </summary>
    public static string NormalizeQuestion(string question)
    {
        var words = question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words).Trim().Trim('¿', '?', '¡', '!', '.', ' ').ToLowerInvariant();
    }

    /// <summary>Identifies a prompt template: editing the template invalidates what it produced.</summary>
    public static string TemplateVersion(string template) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(template)))[..16];
}
