using AgentX.Core.Services.Analytics.Models;

namespace AgentX.Core.Services.Analytics;

/// <summary>
/// Provides aggregated analytics and usage metrics derived from the Agent-X SQLite database.
/// All methods are read-only and use AsNoTracking for maximum query performance. A read that fails
/// throws: the caller says that the figures could not be read, or keeps the last ones, and never
/// shows zeros nobody counted.
/// </summary>
public interface IAnalyticsService
{
    /// <summary>
    /// Returns a top-level summary of all activity in the application.
    /// </summary>
    Task<AnalyticsSummary> GetSummaryAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns conversation counts grouped by day for the specified number of trailing days.
    /// Days with no activity are included with a count of zero.
    /// </summary>
    /// <param name="days">Number of trailing days to include (default: 30).</param>
    Task<IReadOnlyList<DailyMetric>> GetDailyConversationMetricsAsync(int days = 30, CancellationToken ct = default);

    /// <summary>
    /// Returns document import counts grouped by day for the specified number of trailing days.
    /// Days with no imports are included with a count of zero.
    /// </summary>
    /// <param name="days">Number of trailing days to include (default: 30).</param>
    Task<IReadOnlyList<DailyMetric>> GetDailyDocumentMetricsAsync(int days = 30, CancellationToken ct = default);

    /// <summary>
    /// Returns search counts grouped by day for the specified number of trailing days.
    /// Days with no searches are included with a count of zero.
    /// </summary>
    /// <param name="days">Number of trailing days to include (default: 30).</param>
    Task<IReadOnlyList<DailyMetric>> GetDailySearchMetricsAsync(int days = 30, CancellationToken ct = default);

    /// <summary>
    /// Returns per-model usage aggregates ordered by conversation count descending.
    /// </summary>
    Task<IReadOnlyList<ModelUsageMetric>> GetModelUsageAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns per-file-type document distribution ordered by document count descending.
    /// </summary>
    Task<IReadOnlyList<FileTypeMetric>> GetFileTypeDistributionAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns inference performance statistics derived from message GenerationTimeMs values.
    /// Returns a zeroed-out <see cref="PerformanceMetrics"/> when no timed messages exist.
    /// </summary>
    Task<PerformanceMetrics> GetPerformanceMetricsAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns workflow execution coverage, reliability, and recent run projections
    /// for the Analytics workflow intelligence section.
    /// </summary>
    Task<WorkflowIntelligenceOverview> GetWorkflowIntelligenceOverviewAsync(
        int maxRecentRuns = 6,
        int maxTopWorkflows = 5,
        int recentActivityDays = 30,
        CancellationToken ct = default);

    /// <summary>
    /// Returns workflow run counts grouped by day for the specified number of trailing days.
    /// Days with no workflow activity are included with a count of zero.
    /// </summary>
    Task<IReadOnlyList<DailyMetric>> GetDailyWorkflowRunMetricsAsync(int days = 30, CancellationToken ct = default);

    /// <summary>
    /// Returns durable conversation-summary coverage metrics and recent summary previews.
    /// </summary>
    Task<ConversationIntelligenceOverview> GetConversationIntelligenceAsync(
        int maxRecent = 6,
        CancellationToken ct = default);

    /// <summary>
    /// Returns durable message-embedding coverage metrics for semantic recall.
    /// </summary>
    Task<ConversationRecallOverview> GetConversationRecallOverviewAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns durable materialized conversation theme metrics plus top theme rows.
    /// </summary>
    Task<ConversationThemeOverview> GetConversationThemeOverviewAsync(
        int maxClusters = 6,
        CancellationToken ct = default);

    /// <summary>
    /// Returns durable daily trend metrics for conversation themes plus a
    /// bounded list of top trend rows for Analytics.
    /// </summary>
    Task<ConversationThemeTrendOverview> GetConversationThemeTrendOverviewAsync(
        int maxThemes = 5,
        int days = 30,
        CancellationToken ct = default);
}
