using AsistenteAyuntamiento.Application.Features.Caching;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace AsistenteAyuntamiento.Application.Tests.Features.Caching;

public class LlmCacheTests
{
    private static ILlmCache Create(params (string Key, string? Value)[] settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => s.Value)).Build();
        return new LlmCache(new InMemoryLlmCacheStore(), configuration);
    }

    [Fact]
    public async Task The_second_lookup_does_not_run_the_factory()
    {
        var cache = Create();
        var calls = 0;
        ValueTask<string> Make(CancellationToken _) { calls++; return ValueTask.FromResult("respuesta"); }

        var first = await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "k", Make);
        var second = await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "k", Make);

        (first, second).Should().Be(("respuesta", "respuesta"));
        calls.Should().Be(1);
    }

    [Fact]
    public async Task Different_keys_are_different_entries()
    {
        var cache = Create();
        var calls = 0;
        ValueTask<int> Make(CancellationToken _) => ValueTask.FromResult(++calls);

        var a = await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "a", Make);
        var b = await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "b", Make);

        a.Should().NotBe(b);
    }

    [Fact]
    public async Task A_failing_factory_caches_nothing()
    {
        var cache = Create();
        var calls = 0;
        ValueTask<string> Make(CancellationToken _)
        {
            calls++;
            return calls == 1 ? throw new InvalidOperationException("modelo caído") : ValueTask.FromResult("ok");
        }

        var failed = async () => await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "k", Make);
        await failed.Should().ThrowAsync<InvalidOperationException>();

        (await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "k", Make)).Should().Be("ok");
        calls.Should().Be(2);
    }

    [Fact]
    public async Task It_can_be_turned_off()
    {
        var cache = Create(("Ai:Cache:Enabled", "false"));
        var calls = 0;
        ValueTask<string> Make(CancellationToken _) { calls++; return ValueTask.FromResult("respuesta"); }

        await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "k", Make);
        await cache.GetOrCreateAsync(LlmCacheLayers.QueryExpansion, "k", Make);

        calls.Should().Be(2);
    }

    [Fact]
    public void Keys_differ_when_any_part_differs_and_hide_the_text()
    {
        var a = LlmCacheKey.Create(LlmCacheLayers.QueryExpansion, "a", "bc");
        var b = LlmCacheKey.Create(LlmCacheLayers.QueryExpansion, "ab", "c");
        var c = LlmCacheKey.Create(LlmCacheLayers.QueryExpansion, "a", "bc");

        a.Should().NotBe(b, "the part boundaries are part of the key");
        a.Should().Be(c);
        LlmCacheKey.Create(LlmCacheLayers.QueryExpansion, "datos personales").Should().NotContain("datos");
    }

    [Theory]
    [InlineData("¿Qué ayudas hay?", "qué ayudas hay")]
    [InlineData("  QUÉ   ayudas hay ", "qué ayudas hay")]
    [InlineData("qué ayudas hay.", "qué ayudas hay")]
    public void Questions_that_only_differ_in_case_spacing_or_punctuation_are_the_same(string question, string expected) =>
        LlmCacheKey.NormalizeQuestion(question).Should().Be(expected);

    [Fact]
    public void An_accent_makes_a_different_question() =>
        LlmCacheKey.NormalizeQuestion("¿Cuándo?").Should().NotBe(LlmCacheKey.NormalizeQuestion("¿Cuando?"));

    [Fact]
    public void Editing_a_template_changes_its_version() =>
        LlmCacheKey.TemplateVersion("Eres un asistente. {0}").Should().NotBe(LlmCacheKey.TemplateVersion("Eres un asistente legal. {0}"));
}
