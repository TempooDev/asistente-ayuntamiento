using AsistenteAyuntamiento.Application.Common.VectorStore;
using AsistenteAyuntamiento.Application.Features.Retrieval;

namespace AsistenteAyuntamiento.Application.Features.Chat.Pipelines;

/// <summary>
/// The "Fuentes consultadas" section, built from the documents sent to the model and appended after its answer. Asking
/// the model for it was not enough: small models (llama3.2) often leave it out or invent the links.
/// </summary>
public static class SourceCitations
{
    public const string Heading = "### Fuentes consultadas";

    /// <summary>
    /// Credit the BOE asks for when its data is reused (https://www.boe.es/informacion/aviso_legal/).
    /// </summary>
    public const string BoeAttribution = "Basado en datos de la [Agencia Estatal Boletín Oficial del Estado](https://www.boe.es).";

    /// <summary>Names the source of the BOJA documents; the bulletin is published for reuse.</summary>
    public const string BojaAttribution = "Fuente de los datos: [Boletín Oficial de la Junta de Andalucía](https://www.juntadeandalucia.es/boja).";

    /// <summary>
    /// One line per document, in the given order, followed by the attribution of each bulletin among them; an empty
    /// string when there is no document.
    /// </summary>
    public static string Format(IEnumerable<(string DocumentId, string Title, string Url)> documents)
    {
        var distinct = documents
            .Where(d => !string.IsNullOrWhiteSpace(d.DocumentId))
            .DistinctBy(d => d.DocumentId)
            .ToList();
        if (distinct.Count == 0)
        {
            return string.Empty;
        }

        var lines = distinct.Select(d => string.IsNullOrWhiteSpace(d.Title) || d.Title == d.DocumentId
            ? $"- [{d.DocumentId}]({d.Url})"
            : $"- [{LinkText(d.Title)}]({d.Url}) ({d.DocumentId})");

        var attributions = new List<string>();
        if (distinct.Any(d => d.DocumentId.StartsWith("BOE-", StringComparison.OrdinalIgnoreCase)))
        {
            attributions.Add(BoeAttribution);
        }
        if (distinct.Any(d => d.DocumentId.StartsWith("BOJA-", StringComparison.OrdinalIgnoreCase)))
        {
            attributions.Add(BojaAttribution);
        }

        var text = $"\n\n{Heading}\n{string.Join('\n', lines)}";
        return attributions.Count == 0 ? text : $"{text}\n\n{string.Join("  \n", attributions)}";
    }

    /// <summary>Baseline: the chunks found in <see cref="VectorCollection.DocumentChunks"/>.</summary>
    public static string FromHits(IEnumerable<VectorSearchHit> hits) => Format(hits.Select(hit =>
    {
        var documentId = hit.GetString(VectorPayloadKeys.DocumentId);
        return (documentId, hit.GetString(VectorPayloadKeys.Title), FlatChunkRagPipeline.GetPublicUrl(hit.GetString(VectorPayloadKeys.Source), documentId));
    }));

    /// <summary>Hierarchical: the parent documents of the retrieved fragments.</summary>
    public static string FromRetrieval(IEnumerable<RetrievalResult> results) => Format(results
        .Where(r => r.Bulletin is not null)
        .Select(r => (r.ParentDocumentId, r.ParentTitle, FlatChunkRagPipeline.GetPublicUrl(r.Bulletin!.Value.ToString(), r.ParentDocumentId))));

    /// <summary>Titles are free text: brackets and line breaks would break the Markdown link.</summary>
    private static string LinkText(string title) =>
        title.ReplaceLineEndings(" ").Replace("[", "(", StringComparison.Ordinal).Replace("]", ")", StringComparison.Ordinal).Trim();
}
