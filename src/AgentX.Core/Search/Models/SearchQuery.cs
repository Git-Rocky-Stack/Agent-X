using AgentX.Core.Documents;
using AgentX.Core.Services.Collections;

namespace AgentX.Core.Search.Models;

/// <summary>
/// Specifies the search strategy to use when querying the document corpus.
/// </summary>
public enum SearchMode
{
    /// <summary>Vector similarity search using embedded query semantics.</summary>
    Semantic,

    /// <summary>Full-text keyword search using SQLite FTS5 with BM25 ranking.</summary>
    Keyword,

    /// <summary>Combined semantic + keyword search merged via Reciprocal Rank Fusion.</summary>
    Hybrid
}

/// <summary>
/// Represents a search query with optional filters and configurable search mode.
/// </summary>
public class SearchQuery
{
    /// <summary>The natural language query text.</summary>
    public required string QueryText { get; init; }

    /// <summary>Maximum number of results to return.</summary>
    public int TopK { get; init; } = 10;

    /// <summary>Minimum similarity score (0.0 to 1.0) to include in results.</summary>
    public float MinScore { get; init; } = 0.3f;

    /// <summary>The collections to look in, or null for every document.</summary>
    public CollectionSet? Collections { get; init; }

    /// <summary>
    /// Optional file type (e.g., "pdf"), or a family such as "code" (see <see cref="DocumentFileTypeFilter"/>).
    /// </summary>
    public string? FileTypeFilter { get; init; }

    /// <summary>Optional date range: only include documents created after this date.</summary>
    public DateTime? CreatedAfter { get; init; }

    /// <summary>Optional date range: only include documents created before this date.</summary>
    public DateTime? CreatedBefore { get; init; }

    /// <summary>
    /// The search mode to use: Semantic (default), Keyword, or Hybrid.
    /// </summary>
    public SearchMode Mode { get; init; } = SearchMode.Semantic;
}
