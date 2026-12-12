using AsistenteAyuntamiento.Application.Common.Prompts;
using AsistenteAyuntamiento.Application.Features.Chat;
using AsistenteAyuntamiento.Application.Features.Chat.Telemetry;
using AsistenteAyuntamiento.Domain.Common.Enums;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

namespace AsistenteAyuntamiento.Application.Features.Ingestion;

public class FragmentEnrichmentService(
    [FromKeyedServices("IngestionKernel")] Kernel kernel,
    IConfiguration configuration,
    ILlmUsageMetrics usageMetrics,
    ILogger<FragmentEnrichmentService> logger) : IFragmentEnrichmentService
{
    /// <summary>Bulletins are shared by every tenant: the ingestion cost is the platform's.</summary>
    private static readonly LlmCallScope Scope = new(LlmCallScope.PlatformTenant, LlmPipelines.Ingestion, LlmOperations.Enrichment);

    private readonly ILogger<FragmentEnrichmentService> _logger = logger;
    private readonly IChatCompletionService _chatCompletionService = kernel.GetRequiredService<IChatCompletionService>();
    private readonly (string Provider, string Model) _model = PlatformModels.Ingestion(configuration);

    public async Task<(string EnrichedText, int LlmCalls, int LlmTokens)> EnrichFragmentAsync(
        BulletinType bulletin,
        string issuingBody,
        string normTitle,
        string normSection,
        string? subSection,
        string originalText,
        CancellationToken cancellationToken = default)
    {
        var breadcrumb = BuildBreadcrumb(bulletin, issuingBody, normTitle, normSection, subSection);

        // Generate synthetic questions
        string syntheticQuestions = "";
        int llmCalls = 0;
        int llmTokens = 0;

        try
        {
            var prompt = string.Format(PromptCatalog.FragmentEnrichment, originalText);

            var result = await _chatCompletionService.CompleteMeteredAsync(prompt, _model, Scope, usageMetrics, cancellationToken);

            syntheticQuestions = result.Content?.Trim() ?? "";
            llmCalls = 1;

            // Real usage when the provider reports it; a rough estimate (4 chars per token) otherwise.
            var usage = TokenUsageExtractor.Extract(result);
            llmTokens = usage.TotalTokens > 0 ? usage.TotalTokens : (prompt.Length + syntheticQuestions.Length) / 4;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generando preguntas sintéticas para la sección {Section}.", normSection);
        }

        var enrichedText = $"{breadcrumb}\n\nPREGUNTAS SINTÉTICAS:\n{syntheticQuestions}\n\n{OriginalContentMarker}\n{originalText}";

        return (enrichedText, llmCalls, llmTokens);
    }

    /// <summary>Separates the breadcrumb and the synthetic questions (used to embed and search) from the fragment's own text.</summary>
    public const string OriginalContentMarker = "CONTENIDO ORIGINAL:";

    /// <summary>
    /// The fragment's own text, without the breadcrumb and the synthetic questions: those help the search find the
    /// fragment, but are not in the bulletin, so a model that reads them can state them as if they were.
    /// A text without the marker (not enriched) is returned unchanged.
    /// </summary>
    public static string OriginalText(string enrichedText)
    {
        var marker = enrichedText.IndexOf(OriginalContentMarker, StringComparison.Ordinal);
        return marker < 0 ? enrichedText : enrichedText[(marker + OriginalContentMarker.Length)..].TrimStart();
    }

    /// <summary>The <c>SUBSECCIÓN</c> segment is only written when the fragment has a sub-section.</summary>
    public static string BuildBreadcrumb(BulletinType bulletin, string issuingBody, string normTitle, string normSection, string? subSection)
    {
        var subSectionPart = string.IsNullOrWhiteSpace(subSection) ? string.Empty : $" | SUBSECCIÓN: {subSection}";
        return $"[BOLETÍN: {bulletin} | ORGANISMO: {issuingBody} | NORMA: {normTitle} | ARTÍCULO: {normSection}{subSectionPart}]";
    }
}


