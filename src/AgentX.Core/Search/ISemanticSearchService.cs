using AgentX.Core.Search.Models;
using AgentX.Core.Services.Collections;

namespace AgentX.Core.Search;

/// <summary>
/// Service for performing semantic (vector-based) search across indexed document chunks.
/// Combines embedding generation, vector similarity search, and result enrichment
/// with document metadata.
/// </summary>
public interface ISemanticSearchService
{
    /// <summary>
    /// Performs a semantic search using the given query.
    /// The query text is embedded, matched against the vector store,
    /// and results are enriched with document metadata. Throws when the embedding model or the
    /// vector store fails, so that a failure is not taken for "nothing found".
    /// </summary>
    /// <param name="query">The search query with optional filters.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Ordered list of search results, highest relevance first.</returns>
    Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken ct = default);

    /// <summary>
    /// Stores a search: in the history, or among the saved searches when
    /// <see cref="SearchHistoryEntry.IsSaved"/> is set. The id and the time are assigned here, and an
    /// entry without a query is ignored. Throws when it cannot be stored.
    /// </summary>
    Task SaveSearchHistoryAsync(SearchHistoryEntry entry);

    /// <summary>
    /// Retrieves the most recent searches, newest first. Saved searches are not among them.
    /// </summary>
    /// <param name="limit">Maximum number of entries to return.</param>
    Task<IReadOnlyList<SearchHistoryEntry>> GetSearchHistoryAsync(int limit = 20);

    /// <summary>
    /// Clears the search history. The searches the user saved stay.
    /// </summary>
    Task ClearSearchHistoryAsync();

    /// <summary>
    /// Retrieves the searches the user saved, newest first.
    /// </summary>
    Task<IReadOnlyList<SearchHistoryEntry>> GetSavedFiltersAsync();

    /// <summary>
    /// Deletes a saved search. Does nothing when there is none with this id.
    /// </summary>
    Task DeleteSavedFilterAsync(long id);
}

/// <summary>
/// A past search or a saved one, with everything needed to run it again.
/// </summary>
public class SearchHistoryEntry
{
    public long Id { get; init; }
    public string QueryText { get; init; } = string.Empty;
    public int ResultCount { get; init; }
    public DateTime SearchedAt { get; init; }

    /// <summary>True for a search the user saved, false for one that was only run.</summary>
    public bool IsSaved { get; init; }

    /// <summary>The mode the search ran in: "semantic", "keyword" or "hybrid".</summary>
    public string SearchType { get; init; } = "semantic";

    /// <summary>The collections the search was narrowed to; null for every document.</summary>
    public CollectionSet? Collections { get; init; }

    /// <summary>The kind of document the search was narrowed to; null for every kind.</summary>
    public string? FileType { get; init; }

    // -- Advanced filter settings ---------------------------------
    public double? MinScore { get; init; }
    public int? MaxResults { get; init; }
    public DateTime? DateAfter { get; init; }
    public DateTime? DateBefore { get; init; }
    public string? SortOrder { get; init; }
}
