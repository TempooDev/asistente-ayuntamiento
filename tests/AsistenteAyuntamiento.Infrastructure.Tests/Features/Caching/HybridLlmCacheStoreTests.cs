using AsistenteAyuntamiento.Application.Common.Interfaces;
using AsistenteAyuntamiento.Infrastructure.Caching;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace AsistenteAyuntamiento.Infrastructure.Tests.Features.Caching;

public class HybridLlmCacheStoreTests
{
    private static ILlmCacheStore Create()
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddHybridCache();
        services.AddSingleton<ILlmCacheStore, HybridLlmCacheStore>();
        return services.BuildServiceProvider().GetRequiredService<ILlmCacheStore>();
    }

    [Fact]
    public async Task Keeps_the_entry_after_the_first_call()
    {
        var store = Create();
        var calls = 0;
        ValueTask<string> Make(CancellationToken _) { calls++; return ValueTask.FromResult("respuesta"); }

        await store.GetOrCreateAsync("k", TimeSpan.FromMinutes(5), Make);
        var second = await store.GetOrCreateAsync("k", TimeSpan.FromMinutes(5), Make);

        second.Should().Be("respuesta");
        calls.Should().Be(1);
    }

    [Fact]
    public async Task Concurrent_callers_of_one_key_run_the_factory_once()
    {
        var store = Create();
        var calls = 0;
        var release = new TaskCompletionSource();
        async ValueTask<string> Make(CancellationToken _)
        {
            Interlocked.Increment(ref calls);
            await release.Task;
            return "respuesta";
        }

        var lookups = Enumerable.Range(0, 5).Select(_ => store.GetOrCreateAsync("k", TimeSpan.FromMinutes(5), Make).AsTask()).ToList();
        release.SetResult();
        await Task.WhenAll(lookups);

        calls.Should().Be(1);
    }

    [Fact]
    public async Task A_failing_factory_keeps_nothing()
    {
        var store = Create();
        var calls = 0;
        ValueTask<string> Make(CancellationToken _)
        {
            calls++;
            return calls == 1 ? throw new InvalidOperationException("modelo caído") : ValueTask.FromResult("ok");
        }

        var failed = async () => await store.GetOrCreateAsync("k", TimeSpan.FromMinutes(5), Make);
        await failed.Should().ThrowAsync<InvalidOperationException>();

        (await store.GetOrCreateAsync("k", TimeSpan.FromMinutes(5), Make)).Should().Be("ok");
    }
}
