using AsistenteAyuntamiento.Application.Features.Chat;
using AsistenteAyuntamiento.Application.Features.Chat.Pipelines;
using AsistenteAyuntamiento.Application.Features.Chat.Telemetry;
using AsistenteAyuntamiento.Application.Features.Generation;
using AsistenteAyuntamiento.Application.Features.Ingestion;
using AsistenteAyuntamiento.Application.Features.Retrieval;
using AsistenteAyuntamiento.Domain.Common.Enums;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Moq;

namespace AsistenteAyuntamiento.Application.Tests.Features.Generation;

/// <summary>
/// The hierarchical answer of a user is recorded in AiCallLogs like the baseline's, and each parent document is
/// labelled so the model can cite it in "Fuentes consultadas" (spec: hierarchical-retrieval).
/// </summary>
public class ClearLanguageGenerationServiceTests
{
    private static readonly List<RetrievalResult> Context = [new(1, "fragmento", 10, "Texto del documento", 1.0)];

    private readonly Mock<IChatCompletionService> _chat = new();
    private readonly Mock<ILlmUsageMetrics> _metrics = new();
    private readonly List<AiCallOutcome> _recorded = [];
    private readonly ClearLanguageGenerationService _sut;

    public ClearLanguageGenerationServiceTests()
    {
        var builder = Kernel.CreateBuilder();
        builder.Services.AddSingleton(_chat.Object);

        var recorder = new Mock<IAiCallRecorder>();
        recorder.Setup(r => r.RecordAsync(It.IsAny<AiCallOutcome>(), It.IsAny<CancellationToken>()))
            .Callback<AiCallOutcome, CancellationToken>((outcome, _) => _recorded.Add(outcome))
            .Returns(Task.CompletedTask);

        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Chat:Provider"] = "openai",
            ["Ai:Chat:Model"] = "gpt-4o-mini",
        }).Build();

        _sut = new ClearLanguageGenerationService(builder.Build(), configuration, _metrics.Object, recorder.Object,
            NullLogger<ClearLanguageGenerationService>.Instance);
    }

    private void Streams(params string[] chunks) =>
        _chat.Setup(s => s.GetStreamingChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Returns(chunks.Select(c => new StreamingChatMessageContent(AuthorRole.Assistant, c)).ToAsyncEnumerable());

    private async Task<string> StreamAsync(LlmCallScope scope)
    {
        var answer = new System.Text.StringBuilder();
        await foreach (var chunk in _sut.GenerateStreamingResponseAsync("¿Qué plazo hay?", Context, scope))
        {
            answer.Append(chunk.Content);
        }
        return answer.ToString();
    }

    [Fact]
    public async Task A_users_answer_is_recorded_with_the_platform_model_tenant_user_and_pipeline()
    {
        Streams("Tienes ", "diez días.");

        var answer = await StreamAsync(new LlmCallScope("org_A", LlmPipelines.Hierarchical) { UserId = "auth0|ana" });

        answer.Should().Be("Tienes diez días.");
        _recorded.Should().ContainSingle().Which.Should().Match<AiCallOutcome>(o =>
            o.ModelId == "gpt-4o-mini" && o.Provider == "openai" && o.TenantId == "org_A" && o.UserId == "auth0|ana"
            && o.Pipeline == LlmPipelines.Hierarchical && o.Success && o.ResponseLength == answer.Length);
        _metrics.Verify(m => m.Record(It.IsAny<LlmCallMetrics>()), Times.Never, "the recorder emits the metrics");
    }

    [Fact]
    public async Task A_stream_that_cannot_start_is_recorded_and_thrown_with_its_code()
    {
        _chat.Setup(s => s.GetStreamingChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("provider down"));

        // Typed like the baseline, never a generic text the Arena would treat as an answer.
        var act = () => StreamAsync(new LlmCallScope("org_A", LlmPipelines.Hierarchical) { UserId = "auth0|ana" });

        (await act.Should().ThrowAsync<LlmStreamInterruptedException>()).Which.ErrorCode.Should().Be(LlmErrorCodes.Unavailable);
        _recorded.Should().ContainSingle().Which.Should().Match<AiCallOutcome>(o =>
            !o.Success && o.ErrorCode == LlmErrorCodes.Unavailable && o.ErrorDetail == "provider down");
    }

    [Fact]
    public async Task A_stream_failing_midway_is_thrown_with_its_code_after_the_text()
    {
        _chat.Setup(s => s.GetStreamingChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Returns(FailAfter("Tienes "));
        var received = new System.Text.StringBuilder();

        var act = async () =>
        {
            await foreach (var chunk in _sut.GenerateStreamingResponseAsync("¿Qué plazo hay?", Context, new LlmCallScope("org_A", LlmPipelines.Hierarchical)))
            {
                received.Append(chunk.Content);
            }
        };

        await act.Should().ThrowAsync<LlmStreamInterruptedException>();
        received.ToString().Should().Be("Tienes ");
    }

    [Fact]
    public async Task A_failed_non_streaming_answer_is_thrown_instead_of_returned_as_text()
    {
        _chat.Setup(s => s.GetChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("provider down"));

        var act = () => _sut.GenerateResponseAsync("¿Qué plazo hay?", Context, new LlmCallScope("org_A", LlmPipelines.Hierarchical));

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    private static async IAsyncEnumerable<StreamingChatMessageContent> FailAfter(string text)
    {
        yield return new StreamingChatMessageContent(AuthorRole.Assistant, text);
        await Task.Yield();
        throw new InvalidOperationException("connection reset");
    }

    [Fact]
    public async Task Without_a_user_only_the_metrics_are_recorded()
    {
        Streams("Respuesta");

        await StreamAsync(new LlmCallScope("org_A", LlmPipelines.Hierarchical));

        _recorded.Should().BeEmpty();
        _metrics.Verify(m => m.Record(It.Is<LlmCallMetrics>(c => c.TenantId == "org_A" && c.ErrorType == null)), Times.Once);
    }

    private static RetrievalResult Boe(long fragmentId = 1, long parentId = 10) => new(
        fragmentId, "fragmento", parentId, "Artículo 1. Se convocan ayudas.", 0.5,
        ParentDocumentId: "BOE-A-2026-1234",
        ParentTitle: "Orden de ayudas al alquiler",
        Bulletin: BulletinType.BOE,
        IssuingBody: "Ministerio de Vivienda",
        PublicationDate: new DateTime(2026, 10, 1));

    [Fact]
    public void A_BOE_document_is_labelled_with_title_bulletin_reference_and_public_url()
    {
        var label = ClearLanguageGenerationService.DocumentLabel(Boe());

        label.Should().Be("[Documento: Orden de ayudas al alquiler | Boletín: BOE | Referencia: BOE-A-2026-1234 | " +
            "Organismo: Ministerio de Vivienda | Fecha: 2026-10-01 | URL: https://www.boe.es/buscar/doc.php?id=BOE-A-2026-1234]");
    }

    [Fact]
    public void A_BOJA_document_uses_the_same_public_url_as_the_baseline()
    {
        var label = ClearLanguageGenerationService.DocumentLabel(new RetrievalResult(1, "x", 2, "texto", 0.1,
            ParentDocumentId: "BOJA-2026-10-1", ParentTitle: "", Bulletin: BulletinType.BOJA));

        label.Should().Be("[Documento: BOJA-2026-10-1 | Boletín: BOJA | Referencia: BOJA-2026-10-1 | URL: https://www.juntadeandalucia.es/boja/2026/10/1]");
    }

    [Fact]
    public async Task The_prompt_labels_each_distinct_parent_once_instead_of_its_database_id()
    {
        ChatHistory? prompt = null;
        _chat.Setup(s => s.GetChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Callback<ChatHistory, PromptExecutionSettings?, Kernel?, CancellationToken>((history, _, _, _) => prompt = history)
            .ReturnsAsync([new ChatMessageContent(AuthorRole.Assistant, "respuesta")]);
        await _sut.GenerateResponseAsync("¿Qué ayudas hay?", [Boe(fragmentId: 1), Boe(fragmentId: 2)],
            new LlmCallScope("tenant", LlmPipelines.Hierarchical));

        var system = prompt!.First().Content;
        system.Should().Contain("Referencia: BOE-A-2026-1234").And.NotContain("ID Documento Padre");
        system!.Split("--- INICIO DE DOCUMENTO LEGAL ---").Should().HaveCount(2, "the two fragments share one parent");
    }

    [Fact]
    public async Task A_streamed_answer_ends_with_the_sources_of_the_documents_sent()
    {
        Streams("Hay ayudas al alquiler.");
        var answer = new System.Text.StringBuilder();

        await foreach (var chunk in _sut.GenerateStreamingResponseAsync("¿Qué ayudas hay?", [Boe()], new LlmCallScope("org_A", LlmPipelines.Hierarchical)))
        {
            answer.Append(chunk.Content);
        }

        answer.ToString().Should().Be("Hay ayudas al alquiler.\n\n### Fuentes consultadas\n" +
            "- [Orden de ayudas al alquiler](https://www.boe.es/buscar/doc.php?id=BOE-A-2026-1234) (BOE-A-2026-1234)\n\n" +
            SourceCitations.BoeAttribution);
    }

    [Fact]
    public async Task A_follow_up_is_answered_with_the_previous_turns_between_the_documents_and_the_question()
    {
        ChatHistory? sent = null;
        _chat.Setup(s => s.GetStreamingChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Callback<ChatHistory, PromptExecutionSettings?, Kernel?, CancellationToken>((history, _, _, _) => sent = history)
            .Returns(new[] { new StreamingChatMessageContent(AuthorRole.Assistant, "La preside el Ministerio.") }.ToAsyncEnumerable());
        List<ChatMessageContent> previous =
        [
            new(AuthorRole.User, "Háblame de la orden de ayudas al alquiler"),
            new(AuthorRole.Assistant, "La orden BOE-A-2026-1234 convoca ayudas..."),
        ];

        await foreach (var _ in _sut.GenerateStreamingResponseAsync("¿Quién la gestiona?", [Boe()], new LlmCallScope("org_A", LlmPipelines.Hierarchical), previous)) { }

        sent!.Select(m => m.Role).Should().Equal(AuthorRole.System, AuthorRole.User, AuthorRole.Assistant, AuthorRole.User);
        sent![0].Content.Should().Contain("Referencia: BOE-A-2026-1234");
        sent[^1].Content.Should().Be("¿Quién la gestiona?");
    }

    [Fact]
    public async Task A_failed_stream_does_not_end_with_sources()
    {
        _chat.Setup(s => s.GetStreamingChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Returns(FailAfter("Hay "));
        var received = new System.Text.StringBuilder();

        var act = async () =>
        {
            await foreach (var chunk in _sut.GenerateStreamingResponseAsync("¿Qué ayudas hay?", [Boe()], new LlmCallScope("org_A", LlmPipelines.Hierarchical)))
            {
                received.Append(chunk.Content);
            }
        };

        await act.Should().ThrowAsync<LlmStreamInterruptedException>();
        received.ToString().Should().NotContain(SourceCitations.Heading);
    }

    [Fact]
    public void Only_the_documents_that_fit_the_budget_are_cited()
    {
        var first = Boe(fragmentId: 1, parentId: 10) with { ParentFullText = new string('x', 1_500) };
        var second = Boe(fragmentId: 2, parentId: 20) with { ParentDocumentId = "BOE-A-2026-9999", ChunkText = "" };

        var context = ClearLanguageGenerationService.BuildContext([first, second with { ParentFullText = new string('y', 5_000) }], maxChars: 1_500);

        SourceCitations.FromRetrieval(context.Included).Should().Contain("BOE-A-2026-1234").And.NotContain("BOE-A-2026-9999");
    }

    private static RetrievalResult Fragment(long fragmentId, long parentId, string chunk, int parentLength) =>
        new(fragmentId, chunk, parentId, new string('x', parentLength), 0.5);

    [Fact]
    public void Parents_that_fit_the_budget_go_whole()
    {
        var context = ClearLanguageGenerationService.BuildContext([Fragment(1, 10, "a", 100), Fragment(2, 20, "b", 100)], maxChars: 1_000);

        context.Included.Should().HaveCount(2);
        context.Excerpted.Should().Be(0);
        context.Text.Should().Contain(new string('x', 100));
    }

    [Fact]
    public void A_parent_over_the_budget_is_replaced_by_its_matching_fragments()
    {
        // The 100,000-character parent would make Ollama drop the whole system prompt; its two fragments are sent.
        var context = ClearLanguageGenerationService.BuildContext(
            [Fragment(1, 10, "plazo de diez días", 100_000), Fragment(2, 10, "cuantía de 500 euros", 100_000)], maxChars: 1_000);

        context.Excerpted.Should().Be(1);
        context.Text.Should().Contain("plazo de diez días").And.Contain("cuantía de 500 euros").And.NotContain(new string('x', 1_000));
    }

    [Fact]
    public void The_fragments_sent_instead_of_a_parent_carry_no_breadcrumb_or_synthetic_questions()
    {
        const string Enriched = "[BOLETÍN: BOE | NORMA: Resolución]\n\nPREGUNTAS SINTÉTICAS:\n¿Cuántos lugares de reciclaje hay?\n\nCONTENIDO ORIGINAL:\nplazo de diez días";

        var context = ClearLanguageGenerationService.BuildContext([Fragment(1, 10, Enriched, 100_000)], maxChars: 1_000);

        context.Excerpted.Should().Be(1);
        context.Text.Should().Contain("plazo de diez días").And.NotContain("PREGUNTAS SINTÉTICAS").And.NotContain("reciclaje").And.NotContain("[BOLETÍN");
    }

    [Theory]
    [InlineData("[BOLETÍN: BOE]\n\nPREGUNTAS SINTÉTICAS:\n¿Plazo?\n\nCONTENIDO ORIGINAL:\ntexto del boletín", "texto del boletín")]
    [InlineData("texto sin enriquecer", "texto sin enriquecer")]
    public void OriginalText_keeps_only_the_fragments_own_text(string enriched, string expected) =>
        FragmentEnrichmentService.OriginalText(enriched).Should().Be(expected);

    [Fact]
    public void The_context_never_exceeds_the_budget_and_keeps_the_best_ranked_document()
    {
        var context = ClearLanguageGenerationService.BuildContext(
            [Fragment(1, 10, new string('a', 5_000), 50_000), Fragment(2, 20, "segundo", 50_000)], maxChars: 2_000);

        context.Included.Should().ContainSingle("the first document used the whole budget");
        context.Text.Should().Contain(new string('a', 1_000));
        context.Text.Length.Should().BeLessThan(2_000 + 500, "only the labels and separators are added to the budget");
    }

    [Fact]
    public async Task The_answer_is_requested_with_an_output_token_limit_every_connector_reads()
    {
        PromptExecutionSettings? sent = null;
        _chat.Setup(s => s.GetStreamingChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Callback<ChatHistory, PromptExecutionSettings?, Kernel?, CancellationToken>((_, settings, _, _) => sent = settings)
            .Returns(new[] { new StreamingChatMessageContent(AuthorRole.Assistant, "Diez días.") }.ToAsyncEnumerable());

        await StreamAsync(new LlmCallScope("org_A", LlmPipelines.Hierarchical));

        sent.Should().NotBeNull();
        sent!.ExtensionData.Should().Contain("max_tokens", ClearLanguageGenerationService.DefaultMaxOutputTokens)
            .And.Contain("num_predict", ClearLanguageGenerationService.DefaultMaxOutputTokens)
            .And.NotContainKey("Temperature", "without Ai:Chat:Temperature the model keeps its default");
    }

    [Fact]
    public void The_temperature_is_sent_only_when_configured()
    {
        ClearLanguageGenerationService.BuildSettings(0, 100).ExtensionData.Should().Contain("Temperature", 0.0);
        ClearLanguageGenerationService.BuildSettings(null, 100).ExtensionData.Should().NotContainKey("Temperature");
    }

    [Fact]
    public async Task A_runaway_answer_is_stopped_with_a_notice_and_still_cites_its_sources()
    {
        // A connector that ignores the limit: endless 100-character chunks.
        var chunk = new string('a', 100);
        var endless = AsyncEnumerable.Repeat(new StreamingChatMessageContent(AuthorRole.Assistant, chunk), 1_000_000);
        _chat.Setup(s => s.GetStreamingChatMessageContentsAsync(It.IsAny<ChatHistory>(), It.IsAny<PromptExecutionSettings?>(), It.IsAny<Kernel?>(), It.IsAny<CancellationToken>()))
            .Returns(endless);

        var answer = await StreamAsync(new LlmCallScope("org_A", LlmPipelines.Hierarchical) { UserId = "auth0|ana" });

        var limit = ClearLanguageGenerationService.DefaultMaxOutputTokens * ClearLanguageGenerationService.GuardCharsPerToken;
        answer.Should().Contain(ClearLanguageGenerationService.TruncatedNotice);
        answer.Length.Should().BeLessThan(limit + 2_000, "the stream stops once past the limit, plus the notice and the sources");
        _recorded.Should().ContainSingle().Which.Success.Should().BeTrue("a stopped answer is not a model failure");
    }
}
