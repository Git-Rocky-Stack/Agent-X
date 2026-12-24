using AgentX.Core.Services.Intelligence.Models;

namespace AgentX.Core.Services.Intelligence;

/// <summary>Summarizes a document section by section and then as a whole.</summary>
public interface IHierarchicalSummaryService
{
    /// <summary>
    /// Summarizes the text of a document and extracts its key points. The text is divided into
    /// sections of half the context window from the settings, every section is summarized, and
    /// the summaries are combined. At most 40 sections are read; of a longer document that many,
    /// spread evenly from its beginning to its end (<c>WasSectionLimitApplied</c>).
    /// </summary>
    /// <param name="documentTitle">The name of the document, for the prompts.</param>
    /// <param name="passages">The text of the document in order.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<HierarchicalSummaryResult> BuildSummaryAsync(
        string documentTitle,
        IReadOnlyList<string> passages,
        CancellationToken ct = default);
}
