namespace AgentX.Core.Data.Entities;

public class SearchHistoryEntity
{
    public long Id { get; set; }
    public string Query { get; set; } = string.Empty;
    public string SearchType { get; set; } = "semantic"; // "semantic", "keyword", "rag"
    public int ResultCount { get; set; }
    public DateTime SearchedAt { get; set; }
    public bool IsSaved { get; set; }
    public string? CollectionFilter { get; set; } // ids of the collections the search was narrowed to, separated by commas

    /// <summary>The kind of document the search was narrowed to ("pdf", "word", ...); null for every kind.</summary>
    public string? FileTypeFilter { get; set; }

    // -- Advanced filter settings ---------------------------------
    public double? MinScore { get; set; }
    public int? MaxResults { get; set; }
    public DateTime? DateAfter { get; set; }
    public DateTime? DateBefore { get; set; }
    public string? SortOrder { get; set; }
}
