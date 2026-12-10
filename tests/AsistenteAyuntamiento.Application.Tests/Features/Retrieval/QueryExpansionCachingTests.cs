using AsistenteAyuntamiento.Application.Features.Caching;
using AsistenteAyuntamiento.Application.Features.Chat;
using AsistenteAyuntamiento.Application.Features.Chat.Telemetry;
using AsistenteAyuntamiento.Application.Features.Retrieval;
using AsistenteAyuntamiento.Application.Tests.Features.Caching;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Moq;

namespace AsistenteAyuntamiento.Application.Tests.Features.Retrieval;

public class QueryExpansionCachingTests
{
    private const string ModelAnswer = """{"query_lexica": "subvencion vivienda", "query_semantica": "Subvenciones para la vivienda joven"}""";

    private readonly Mock<IChatCompletionService> _chat = new();
    private int _modelCalls;

    private QueryExpansionService CreateSut(bool withCache = true, string answer = ModelAnswer)
    {
        _chat.Setup(c => c.GetChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Callback(() => _modelCalls++)
            .ReturnsAsync([new ChatMessageContent(AuthorRole.Assistant, answer)]);
        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton(_chat.Object);

        var configuration = new ConfigurationBuilder().Build();
        ILlmCache? cache = withCache ? new LlmCache(new InMemoryLlmCacheStore(), configuration) : null;

        return new QueryExpansionService(builder.Build(), configuration, Mock.Of<ILlmUsageMetrics>(),
            Mock.Of<IAiCallRecorder>(), NullLogger<QueryExpansionService>.Instance, cache);
    }

    private static LlmCallScope Scope(bool bypass = false) => new("org_A", LlmPipelines.Hierarchical) { BypassCache = bypass };

    [Fact]
    public async Task The_same_question_calls_the_model_once()
    {
        var sut = CreateSut();

        var first = await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());
        var second = await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());

        _modelCalls.Should().Be(1);
        second.SemanticQuery.Should().Be(first.SemanticQuery).And.Be("Subvenciones para la vivienda joven");
    }

    [Fact]
    public async Task Another_tenant_shares_the_entry_because_no_tenant_data_goes_in()
    {
        var sut = CreateSut();

        await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());
        await sut.ExpandQueryAsync("qué subvenciones hay para vivienda", new LlmCallScope("org_B", LlmPipelines.Hierarchical));

        _modelCalls.Should().Be(1);
    }

    [Fact]
    public async Task The_same_words_after_a_different_conversation_are_a_new_question()
    {
        var sut = CreateSut();

        await sut.ExpandQueryAsync("¿Y el plazo?", [new(AuthorRole.User, "Háblame de la beca A")], Scope());
        await sut.ExpandQueryAsync("¿Y el plazo?", [new(AuthorRole.User, "Háblame de la beca B")], Scope());

        _modelCalls.Should().Be(2, "'el plazo' refers to a different grant in each conversation");
    }

    [Fact]
    public async Task A_caller_changing_its_result_does_not_change_the_next_one()
    {
        var sut = CreateSut();

        var first = await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());
        first.MunicipalityFilter = "Otro municipio";
        first.SemanticQuery = "cambiado";
        var second = await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());

        second.MunicipalityFilter.Should().BeNull();
        second.SemanticQuery.Should().Be("Subvenciones para la vivienda joven");
    }

    [Fact]
    public async Task Bypassing_the_cache_always_calls_the_model()
    {
        var sut = CreateSut();

        await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope(bypass: true));
        await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope(bypass: true));

        _modelCalls.Should().Be(2);
    }

    [Fact]
    public async Task Without_a_cache_every_question_calls_the_model()
    {
        var sut = CreateSut(withCache: false);

        await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());
        await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());

        _modelCalls.Should().Be(2);
    }

    [Fact]
    public async Task An_unparseable_answer_falls_back_and_is_not_cached()
    {
        var sut = CreateSut(answer: "no es json");

        var first = await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());
        await sut.ExpandQueryAsync("¿Qué subvenciones hay para vivienda?", Scope());

        first.SemanticQuery.Should().Contain("subvenciones");
        _modelCalls.Should().Be(2, "a fallback is a degraded result: the next request tries the model again");
    }
}
