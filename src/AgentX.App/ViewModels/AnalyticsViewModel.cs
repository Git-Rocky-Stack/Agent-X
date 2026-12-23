using System.Collections.ObjectModel;
using System.Globalization;
using AgentX.App.Controls;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Analytics;
using AgentX.Core.Services.Analytics.Models;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Intelligence;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// How Agent-X has been used. Every section has a flag that is true only when its figures were read
/// and there is something in them; the page leaves the other sections out.
/// </summary>
public partial class AnalyticsViewModel : ObservableObject, IDisposable
{
    private const int ActivityDays = 30;

    /// <summary>How many models or document types are listed; the last row adds up the rest.</summary>
    private const int ShareRows = 6;

    /// <summary>How many conversations one visit brings up to date.</summary>
    private const int RefreshLimit = 4;

    private readonly IAnalyticsService _analyticsService;
    private readonly IConversationRecallService _conversationRecallService;
    private readonly IConversationSummaryService _conversationSummaryService;
    private readonly IConversationThemeClusterService _conversationThemeClusterService;
    private readonly IConversationThemeTrendService _conversationThemeTrendService;
    private readonly IOperationsDrillInService? _operationsDrillInService;
    private readonly ILocalizationService _localization;
    private readonly ILogger _log;

    // -- State ----------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BusyText))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    private bool _isLoading;

    /// <summary>True while a model brings the conversation sections up to date.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BusyText))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    private bool _isRefreshingConversations;

    [ObservableProperty] private bool _hasError;

    /// <summary>What the page is waiting for, or empty.</summary>
    public string BusyText => IsLoading
        ? _localization.GetString("Ana_BusyReading")
        : IsRefreshingConversations ? _localization.GetString("Ana_BusySummaries") : string.Empty;

    // -- Totals ---------------------------------------------------------------

    [ObservableProperty] private bool _hasTotals;
    [ObservableProperty] private string _totalConversations = string.Empty;
    [ObservableProperty] private string _totalMessages = string.Empty;
    [ObservableProperty] private string _totalTokensUsed = string.Empty;
    [ObservableProperty] private string _tokensPerMessage = string.Empty;
    [ObservableProperty] private string _tokensPerConversation = string.Empty;
    [ObservableProperty] private string _totalDocuments = string.Empty;
    [ObservableProperty] private string _documentsIndexed = string.Empty;
    [ObservableProperty] private string _totalSearches = string.Empty;
    [ObservableProperty] private string _totalWorkflowRuns = string.Empty;

    // -- Activity -------------------------------------------------------------

    [ObservableProperty] private bool _hasActivity;
    [ObservableProperty] private IReadOnlyList<ActivityStrip> _activity = [];
    [ObservableProperty] private string _firstActivityDay = string.Empty;
    [ObservableProperty] private string _lastActivityDay = string.Empty;

    // -- Workflows ------------------------------------------------------------

    [ObservableProperty] private bool _hasWorkflowRuns;
    [ObservableProperty] private string _workflowRunsTotal = string.Empty;
    [ObservableProperty] private string _workflowSuccessRate = string.Empty;
    [ObservableProperty] private string _workflowAverageRunDuration = string.Empty;
    [ObservableProperty] private string _workflowsUsedRecently = string.Empty;
    [ObservableProperty] private IReadOnlyList<AnalyticsWorkflowTopItem> _topWorkflows = [];
    [ObservableProperty] private IReadOnlyList<AnalyticsWorkflowRecentRunItem> _recentWorkflowRuns = [];

    // -- Response time --------------------------------------------------------

    [ObservableProperty] private bool _hasPerformanceData;
    [ObservableProperty] private string _perfAverage = string.Empty;
    [ObservableProperty] private string _perfMedian = string.Empty;
    [ObservableProperty] private string _perfP95 = string.Empty;
    [ObservableProperty] private string _perfFastest = string.Empty;
    [ObservableProperty] private string _perfSlowest = string.Empty;
    [ObservableProperty] private string _perfTokensPerSecond = string.Empty;

    // -- Models and document types --------------------------------------------

    [ObservableProperty] private IReadOnlyList<AnalyticsShareItem> _modelUsage = [];
    [ObservableProperty] private IReadOnlyList<AnalyticsShareItem> _fileTypes = [];

    // -- Conversation summaries -----------------------------------------------

    [ObservableProperty] private bool _hasConversationSummaries;
    [ObservableProperty] private string _summarizedConversations = string.Empty;
    [ObservableProperty] private string _staleConversationSummaries = string.Empty;
    [ObservableProperty] private string _pendingSummaryRefreshes = string.Empty;
    [ObservableProperty] private IReadOnlyList<AnalyticsConversationSummaryItem> _recentConversationSummaries = [];

    /// <summary>The conversation Operations sent the user here for; its summary is first in the list.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshFocusedConversationSummaryCommand))]
    private long _focusedConversationSummaryId;

    [ObservableProperty] private string _focusedConversationSourceLabel = string.Empty;

    [ObservableProperty] private string _summaryResultMessage = string.Empty;

    /// <summary>The word <see cref="StatusToneResolver"/> takes the lamp's colour from.</summary>
    [ObservableProperty] private string _summaryResultStatus = string.Empty;

    // -- Conversation themes --------------------------------------------------

    [ObservableProperty] private bool _hasThemes;
    [ObservableProperty] private string _themeCount = string.Empty;
    [ObservableProperty] private string _themedConversations = string.Empty;
    [ObservableProperty] private string _newThemes = string.Empty;
    [ObservableProperty] private IReadOnlyList<AnalyticsThemeItem> _themes = [];

    // -- Find past messages ---------------------------------------------------

    [ObservableProperty] private bool _hasSearchableMessages;
    [ObservableProperty] private string _recallCoverage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunConversationRecallCommand))]
    private string _recallQuery = string.Empty;

    [ObservableProperty] private string _recallStatusMessage = string.Empty;
    [ObservableProperty] private string _recallStatus = string.Empty;
    [ObservableProperty] private IReadOnlyList<AnalyticsConversationRecallItem> _conversationRecallResults = [];

    public AnalyticsViewModel(
        IAnalyticsService analyticsService,
        IConversationRecallService conversationRecallService,
        IConversationSummaryService conversationSummaryService,
        IConversationThemeClusterService conversationThemeClusterService,
        IConversationThemeTrendService conversationThemeTrendService,
        ILogger logger,
        ILocalizationService localization,
        IOperationsDrillInService? operationsDrillInService = null)
    {
        _analyticsService = analyticsService ?? throw new ArgumentNullException(nameof(analyticsService));
        _conversationRecallService = conversationRecallService ?? throw new ArgumentNullException(nameof(conversationRecallService));
        _conversationSummaryService = conversationSummaryService ?? throw new ArgumentNullException(nameof(conversationSummaryService));
        _conversationThemeClusterService = conversationThemeClusterService ?? throw new ArgumentNullException(nameof(conversationThemeClusterService));
        _conversationThemeTrendService = conversationThemeTrendService ?? throw new ArgumentNullException(nameof(conversationThemeTrendService));
        _operationsDrillInService = operationsDrillInService;
        _log = logger?.ForContext<AnalyticsViewModel>()
               ?? throw new ArgumentNullException(nameof(logger));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
    }

    // -- Loading --------------------------------------------------------------

    public async Task LoadDataAsync(CancellationToken ct = default)
    {
        IsLoading = true;
        HasError = false;

        try
        {
            // One after the other: the sections share one database context.
            HasTotals = await ReadAsync("totals", () => LoadTotalsAsync(ct));
            HasActivity = await ReadAsync("activity", () => LoadActivityAsync(ct));
            HasWorkflowRuns = await ReadAsync("workflows", () => LoadWorkflowsAsync(ct));
            HasPerformanceData = await ReadAsync("response times", () => LoadPerformanceAsync(ct));
            if (!await ReadAsync("models", () => LoadModelUsageAsync(ct))) ModelUsage = [];
            if (!await ReadAsync("document types", () => LoadFileTypesAsync(ct))) FileTypes = [];
            await LoadConversationSectionsAsync(ct);
        }
        finally
        {
            IsLoading = false;
        }

        await RefreshConversationSectionsAsync(ct);
    }

    private async Task LoadConversationSectionsAsync(CancellationToken ct)
    {
        HasConversationSummaries = await ReadAsync("conversation summaries", () => LoadConversationSummariesAsync(ct));
        HasThemes = await ReadAsync("conversation themes", () => LoadThemesAsync(ct));
        HasSearchableMessages = await ReadAsync("searchable messages", () => LoadRecallCoverageAsync(ct));
    }

    /// <summary>
    /// Reads one section. True when it has something to show. A section that cannot be read is left
    /// out and the page says so, instead of showing zeros nobody counted.
    /// </summary>
    private async Task<bool> ReadAsync(string section, Func<Task<bool>> load)
    {
        try
        {
            return await load();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Analytics: failed to load {Section}", section);
            HasError = true;
            return false;
        }
    }

    /// <summary>
    /// Brings the summaries, embeddings and themes up to date and shows them again. A model does
    /// this work and it can take many seconds, so it runs after the stored figures are on screen.
    /// </summary>
    private async Task RefreshConversationSectionsAsync(CancellationToken ct)
    {
        IsRefreshingConversations = true;

        try
        {
            await BringUpToDateAsync("summaries", () => _conversationSummaryService.RefreshStaleSummariesAsync(RefreshLimit, ct));
            await BringUpToDateAsync("embeddings", () => _conversationRecallService.RefreshRecentConversationEmbeddingsAsync(RefreshLimit, ct));
            await BringUpToDateAsync("themes", () => _conversationThemeClusterService.RefreshStaleClustersAsync(RefreshLimit, ct));
            await BringUpToDateAsync("theme trends", () => _conversationThemeTrendService.RefreshRecentClusterTrendsAsync(RefreshLimit, ActivityDays, ct));
            await LoadConversationSectionsAsync(ct);
        }
        finally
        {
            IsRefreshingConversations = false;
        }
    }

    private async Task BringUpToDateAsync(string what, Func<Task<int>> refresh)
    {
        try
        {
            _log.Debug("Analytics: refreshed {Count} conversation {What}", await refresh(), what);
        }
        catch (Exception ex)
        {
            // The stored figures stay on screen, and the section counts what is still waiting.
            _log.Warning(ex, "Analytics: refreshing conversation {What} failed", what);
        }
    }

    private async Task<bool> LoadTotalsAsync(CancellationToken ct)
    {
        var summary = await _analyticsService.GetSummaryAsync(ct);

        TotalConversations = FormatNumber(summary.TotalConversations);
        TotalMessages = FormatNumber(summary.TotalMessages);
        TotalTokensUsed = FormatNumber(summary.TotalTokensUsed);
        TokensPerMessage = _localization.GetString(
            "Ana_TokensPerMessage", FormatNumber((long)Math.Round(summary.AverageTokensPerMessage)));
        TokensPerConversation = _localization.GetString(
            "Ana_TokensPerConversation",
            FormatNumber(summary.TotalConversations > 0
                ? (long)Math.Round(summary.TotalTokensUsed / (double)summary.TotalConversations)
                : 0));
        TotalDocuments = FormatNumber(summary.TotalDocuments);
        DocumentsIndexed = _localization.GetString(
            "Docs_IndexedOf", FormatNumber(summary.DocumentsIndexedCount), FormatNumber(summary.TotalDocuments));
        TotalSearches = FormatNumber(summary.TotalSearches);
        TotalWorkflowRuns = FormatNumber(summary.TotalWorkflowRuns);
        return true;
    }

    private async Task<bool> LoadActivityAsync(CancellationToken ct)
    {
        var conversations = await _analyticsService.GetDailyConversationMetricsAsync(ActivityDays, ct);
        var documents = await _analyticsService.GetDailyDocumentMetricsAsync(ActivityDays, ct);
        var searches = await _analyticsService.GetDailySearchMetricsAsync(ActivityDays, ct);
        var runs = await _analyticsService.GetDailyWorkflowRunMetricsAsync(ActivityDays, ct);

        Activity =
        [
            BuildStrip(_localization.GetString("Ana_ConvOverline/Label"), conversations),
            BuildStrip(_localization.GetString("Ana_DocsImported"), documents),
            BuildStrip(_localization.GetString("Ana_SearchesOverline/Label"), searches),
            BuildStrip(_localization.GetString("Ana_TotalRunsOverline/Label"), runs)
        ];
        FirstActivityDay = conversations.Count > 0 ? FormatDay(conversations[0].Date) : string.Empty;
        LastActivityDay = conversations.Count > 0 ? FormatDay(conversations[^1].Date) : string.Empty;

        return new[] { conversations, documents, searches, runs }.Any(series => series.Any(day => day.Count > 0));
    }

    private async Task<bool> LoadWorkflowsAsync(CancellationToken ct)
    {
        var overview = await _analyticsService.GetWorkflowIntelligenceOverviewAsync(ct: ct);
        var finishedRuns = overview.SuccessfulRuns + overview.FailedOrCancelledRuns;

        WorkflowRunsTotal = FormatNumber(overview.TotalRuns);
        WorkflowSuccessRate = finishedRuns > 0
            ? Figures.Percent(overview.SuccessRate)
            : _localization.GetString("Ana_NotAvailable");
        WorkflowAverageRunDuration = overview.AverageRunDurationMs > 0
            ? FormatDuration(overview.AverageRunDurationMs)
            : _localization.GetString("Ana_NotAvailable");
        WorkflowsUsedRecently = FormatNumber(overview.ActiveWorkflowsRecently);

        TopWorkflows = overview.TopWorkflows.Select(workflow => new AnalyticsWorkflowTopItem
        {
            WorkflowName = workflow.WorkflowName,
            UseLabel = workflow.SuccessfulRuns + workflow.FailedOrCancelledRuns > 0
                ? _localization.GetString("Ana_WorkflowUse", workflow.RunCount, Figures.Percent(workflow.SuccessRate))
                : _localization.GetString("Ana_WorkflowUseUnfinished", workflow.RunCount),
            LastRunLabel = FormatHelper.TimeAgoWithMonths(workflow.LastRunAt)
        }).ToList();

        RecentWorkflowRuns = overview.RecentRuns.Select(run => new AnalyticsWorkflowRecentRunItem
        {
            WorkflowName = run.WorkflowName,
            Status = run.Status,
            StatusLabel = BuildWorkflowStatusLabel(run.Status),
            TimeLabel = run.DurationMs is > 0
                ? $"{FormatHelper.TimeAgoWithMonths(run.StartedAt)}, {FormatDuration(run.DurationMs.Value)}"
                : FormatHelper.TimeAgoWithMonths(run.StartedAt),
            PreviewText = run.PreviewText
        }).ToList();

        return overview.TotalRuns > 0;
    }

    private async Task<bool> LoadPerformanceAsync(CancellationToken ct)
    {
        var perf = await _analyticsService.GetPerformanceMetricsAsync(ct);

        PerfAverage = FormatDuration(perf.AverageResponseTimeMs);
        PerfMedian = FormatDuration(perf.MedianResponseTimeMs);
        PerfP95 = FormatDuration(perf.P95ResponseTimeMs);
        PerfFastest = FormatDuration(perf.FastestResponseMs);
        PerfSlowest = FormatDuration(perf.SlowestResponseMs);
        PerfTokensPerSecond = perf.AverageTokensPerSecond > 0
            ? _localization.GetString("Ana_TokensPerSecond", perf.AverageTokensPerSecond.ToString("F1", CultureInfo.CurrentCulture))
            : _localization.GetString("Ana_NotAvailable");

        return perf.AverageResponseTimeMs > 0;
    }

    private async Task<bool> LoadModelUsageAsync(CancellationToken ct)
    {
        var metrics = await _analyticsService.GetModelUsageAsync(ct);

        ModelUsage = BuildShares(
            metrics.Select(model => new Share(
                string.IsNullOrEmpty(model.ModelId) ? _localization.GetString("Ana_UnknownModel") : model.ModelId,
                model.ConversationCount,
                model.TotalTokens,
                model.Percentage)).ToList(),
            share => _localization.GetString("Ana_ModelDetail", FormatNumber(share.Count), FormatNumber(share.Amount)));
        return true;
    }

    private async Task<bool> LoadFileTypesAsync(CancellationToken ct)
    {
        var metrics = await _analyticsService.GetFileTypeDistributionAsync(ct);

        FileTypes = BuildShares(
            metrics.Select(type => new Share(
                type.FileType.ToUpperInvariant(), type.Count, type.TotalSizeBytes, type.Percentage)).ToList(),
            share => _localization.GetString(
                "Ana_FileTypeDetail", FormatNumber(share.Count), FormatHelper.FormatBytes(share.Amount)));
        return true;
    }

    /// <summary>One part of a whole before it is worded: how many, and how much (tokens or bytes).</summary>
    private sealed record Share(string Name, long Count, long Amount, double Percentage);

    /// <summary>The largest parts first, with the many small ones added up in a last row.</summary>
    private List<AnalyticsShareItem> BuildShares(List<Share> shares, Func<Share, string> describe)
    {
        if (shares.Count > ShareRows)
        {
            var rest = shares.Skip(ShareRows - 1).ToList();
            shares =
            [
                .. shares.Take(ShareRows - 1),
                new Share(
                    _localization.GetString("Ana_OtherShares"),
                    rest.Sum(share => share.Count),
                    rest.Sum(share => share.Amount),
                    rest.Sum(share => share.Percentage))
            ];
        }

        return shares.Select(share => new AnalyticsShareItem
        {
            Name = share.Name,
            Detail = describe(share),
            Percentage = share.Percentage
        }).ToList();
    }

    private async Task<bool> LoadConversationSummariesAsync(CancellationToken ct)
    {
        var overview = await _analyticsService.GetConversationIntelligenceAsync(ct: ct);

        SummarizedConversations = FormatNumber(overview.SummarizedConversations);
        StaleConversationSummaries = FormatNumber(overview.StaleConversations);
        PendingSummaryRefreshes = FormatNumber(overview.PendingRefreshes);
        RecentConversationSummaries = PutFocusedFirst(overview.RecentSummaries.Select(BuildSummaryItem).ToList());

        return overview.SummarizedConversations > 0 || overview.PendingRefreshes > 0;
    }

    private AnalyticsConversationSummaryItem BuildSummaryItem(ConversationSummaryMetric summary)
    {
        var (status, label) = summary switch
        {
            { HasRefreshError: true } => ("error", _localization.GetString("Ana_SummaryRefreshIssue")),
            { IsStale: true, PendingMessageCount: > 0 } =>
                ("stale", _localization.GetString("Ana_SummaryNewMessages", summary.PendingMessageCount)),
            _ => ("current", _localization.GetString("Ana_SummaryCurrent"))
        };

        return new AnalyticsConversationSummaryItem
        {
            ConversationId = summary.ConversationId,
            Title = summary.Title,
            CoverageLabel = _localization.GetString("Ana_SummaryCovers", summary.CoveredMessageCount),
            GeneratedAtLabel = FormatHelper.TimeAgoWithMonths(summary.GeneratedAt),
            Status = status,
            StatusLabel = label,
            PreviewText = summary.PreviewText,
            KeyPoints = summary.KeyPoints.ToList()
        };
    }

    /// <summary>Moves the summary Operations asked for to the top, and drops a request that has none.</summary>
    private List<AnalyticsConversationSummaryItem> PutFocusedFirst(List<AnalyticsConversationSummaryItem> items)
    {
        if (_operationsDrillInService?.ConsumePendingConversationRequest() is { ConversationId: > 0 } request)
        {
            FocusedConversationSummaryId = request.ConversationId;
            FocusedConversationSourceLabel = request.SourceLabel;
            SummaryResultMessage = string.Empty;
        }

        var index = items.FindIndex(item => item.ConversationId == FocusedConversationSummaryId);
        if (index < 0)
        {
            DismissFocusedConversationLanding();
            return items;
        }

        var focused = items[index];
        items.RemoveAt(index);
        items.Insert(0, focused);
        return items;
    }

    private async Task<bool> LoadThemesAsync(CancellationToken ct)
    {
        var overview = await _analyticsService.GetConversationThemeOverviewAsync(ct: ct);

        // The two lists are ranked differently, so ask for every theme's days and match them by id.
        var trends = await _analyticsService.GetConversationThemeTrendOverviewAsync(int.MaxValue, ActivityDays, ct);
        var daysByTheme = trends.Trends.ToDictionary(trend => trend.ClusterId, trend => trend.DailySeries);

        ThemeCount = FormatNumber(overview.ActiveThemeClusters);
        ThemedConversations = FormatNumber(overview.ClusteredConversations);
        NewThemes = FormatNumber(overview.NewThemes7d);
        Themes = overview.Clusters.Select(theme => new AnalyticsThemeItem
        {
            Name = theme.Label,
            PreviewText = theme.PreviewText,
            DetailLabel = _localization.GetString(
                "Ana_ThemeDetail", theme.ConversationCount, theme.ActiveConversationCount7d),
            LastActiveLabel = FormatHelper.TimeAgoWithMonths(theme.LastActiveAt),
            ConversationsLabel = theme.RecentConversationTitles.Count > 0
                ? _localization.GetString("Ana_ThemeConversations", string.Join(", ", theme.RecentConversationTitles))
                : string.Empty,
            Strip = daysByTheme.TryGetValue(theme.ClusterId, out var days)
                ? BuildStrip(theme.Label, days.Select(day => (day.Date, day.ActiveConversationCount)).ToList())
                : null
        }).ToList();

        return Themes.Count > 0;
    }

    private async Task<bool> LoadRecallCoverageAsync(CancellationToken ct)
    {
        var overview = await _analyticsService.GetConversationRecallOverviewAsync(ct);
        var messages = overview.EmbeddedMessages + overview.PendingMessageEmbeddings;

        RecallCoverage = _localization.GetString(
            "Ana_RecallCoverage", FormatNumber(overview.EmbeddedMessages), FormatNumber(messages));
        return messages > 0;
    }

    // -- Commands -------------------------------------------------------------

    private bool CanRefresh() => !IsLoading && !IsRefreshingConversations;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => LoadDataAsync();

    [RelayCommand]
    private void DismissFocusedConversationLanding()
    {
        FocusedConversationSummaryId = 0;
        FocusedConversationSourceLabel = string.Empty;
    }

    private bool CanRefreshFocusedConversationSummary() => FocusedConversationSummaryId > 0;

    [RelayCommand(CanExecute = nameof(CanRefreshFocusedConversationSummary))]
    private async Task RefreshFocusedConversationSummaryAsync(CancellationToken ct = default)
    {
        var conversationId = FocusedConversationSummaryId;
        var title = RecentConversationSummaries
            .FirstOrDefault(item => item.ConversationId == conversationId)?
            .Title ?? string.Empty;

        try
        {
            if (!await _conversationSummaryService.RefreshConversationSummaryAsync(conversationId, ct))
            {
                ShowSummaryResult("idle", _localization.GetString("Ana_SummaryUnchanged", title));
                return;
            }

            DismissFocusedConversationLanding();
            HasConversationSummaries = await ReadAsync("conversation summaries", () => LoadConversationSummariesAsync(ct));
            ShowSummaryResult("success", _localization.GetString("Ana_SummaryResolved", title));
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Analytics: summary refresh failed for conversation {ConversationId}", conversationId);
            ShowSummaryResult("failed", _localization.GetString("Ana_SummaryRefreshFailed"));
        }
    }

    private void ShowSummaryResult(string status, string message)
    {
        SummaryResultStatus = status;
        SummaryResultMessage = message;
    }

    private bool CanRunConversationRecall() => !string.IsNullOrWhiteSpace(RecallQuery);

    [RelayCommand(CanExecute = nameof(CanRunConversationRecall))]
    private async Task RunConversationRecallAsync(CancellationToken ct = default)
    {
        ConversationRecallResults = [];
        ShowRecallStatus("running", _localization.GetString("Ana_RecallRunning"));

        try
        {
            await _conversationRecallService.RefreshRecentConversationEmbeddingsAsync(6, ct);

            var results = await _conversationRecallService
                .SearchRelevantMessagesAsync(RecallQuery, maxResults: 6, minSimilarity: 0.68f, ct: ct);

            ConversationRecallResults = results.Select(result => new AnalyticsConversationRecallItem
            {
                ConversationId = result.ConversationId,
                ConversationTitle = result.ConversationTitle,
                SourceLabel = result.Role == "assistant"
                    ? _localization.GetString("Ana_RecallFromAssistant", FormatHelper.TimeAgoWithMonths(result.Timestamp))
                    : _localization.GetString("Ana_RecallFromYou", FormatHelper.TimeAgoWithMonths(result.Timestamp)),
                SimilarityLabel = _localization.GetString("Ana_RecallMatchPercent", Math.Round(result.Similarity * 100)),
                PreviewText = result.ContentPreview
            }).ToList();

            ShowRecallStatus("idle", results.Count == 0 ? _localization.GetString("Ana_RecallNoMatches") : string.Empty);
            HasSearchableMessages = await ReadAsync("searchable messages", () => LoadRecallCoverageAsync(ct));
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Analytics: searching past messages failed");
            ShowRecallStatus("failed", _localization.GetString("Ana_RecallFailed"));
        }
    }

    private void ShowRecallStatus(string status, string message)
    {
        RecallStatus = status;
        RecallStatusMessage = message;
    }

    // -- Wording --------------------------------------------------------------

    private ActivityStrip BuildStrip(string name, IReadOnlyList<DailyMetric> days) =>
        BuildStrip(name, days.Select(day => (day.Date, day.Count)).ToList());

    private ActivityStrip BuildStrip(string name, IReadOnlyList<(DateTime Date, int Count)> days)
    {
        var total = days.Sum(day => day.Count);
        var busiest = days.OrderByDescending(day => day.Count).ThenByDescending(day => day.Date).FirstOrDefault();

        return new ActivityStrip(
            name,
            FormatNumber(total),
            total > 0 ? _localization.GetString("Ana_StripPeak", busiest.Count) : string.Empty,
            total > 0
                ? _localization.GetString("Ana_StripSummary", name, total, FormatDay(busiest.Date), busiest.Count)
                : _localization.GetString("Ana_StripSummaryNone", name),
            days.Select(day => new DayCount(
                day.Count, _localization.GetString("Ana_StripDay", FormatDay(day.Date), day.Count))).ToList());
    }

    private string BuildWorkflowStatusLabel(string status) => status switch
    {
        "completed" => _localization.GetString("Ana_RunStatusCompleted"),
        "failed" => _localization.GetString("Ana_RunStatusFailed"),
        "cancelled" => _localization.GetString("Ana_RunStatusCancelled"),
        "running" => _localization.GetString("Ana_RunStatusRunning"),
        "pending" => _localization.GetString("Ana_RunStatusPending"),
        _ => _localization.GetString("Ana_RunStatusUnknown")
    };

    /// <summary>A day and its short month in the reader's own order: Nov 24, or 24. Nov.</summary>
    private static string FormatDay(DateTime date) => date.ToString(
        CultureInfo.CurrentCulture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), CultureInfo.CurrentCulture);

    private static string FormatNumber(long value) => value switch
    {
        >= 1_000_000 => (value / 1_000_000.0).ToString("F1", CultureInfo.CurrentCulture) + "M",
        >= 10_000 => (value / 1_000.0).ToString("F1", CultureInfo.CurrentCulture) + "K",
        _ => Figures.Grouped(value)
    };

    private string FormatDuration(double ms) => ms switch
    {
        >= 60_000 => _localization.GetString("Ana_DurationMinutes", (ms / 60_000.0).ToString("F1", CultureInfo.CurrentCulture)),
        >= 1_000 => _localization.GetString("Ana_DurationSeconds", (ms / 1_000.0).ToString("F1", CultureInfo.CurrentCulture)),
        _ => _localization.GetString("Ana_DurationMilliseconds", ms.ToString("F0", CultureInfo.CurrentCulture))
    };

    public void Dispose()
    {
        _log.Debug("AnalyticsViewModel disposed");
    }
}

// -- Rows on the page -----------------------------------------------------

/// <summary>Something counted per day: its total, its busiest day in words, and the days themselves.</summary>
/// <param name="Name">What is counted.</param>
/// <param name="Total">The sum over all days.</param>
/// <param name="Peak">The busiest day's count, which is the height of the tallest bar. Empty when nothing happened.</param>
/// <param name="Summary">The whole strip in one sentence, for screen readers.</param>
/// <param name="Days">The days, oldest first.</param>
public sealed record ActivityStrip(string Name, string Total, string Peak, string Summary, IReadOnlyList<DayCount> Days);

/// <summary>One part of a whole: a model's share of the conversations, or a file type's of the documents.</summary>
public sealed class AnalyticsShareItem
{
    public string Name { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public double Percentage { get; init; }
    public string PercentageLabel => Figures.Percent(Percentage);
}

/// <summary>A workflow and how often it ran.</summary>
public sealed class AnalyticsWorkflowTopItem
{
    public string WorkflowName { get; init; } = string.Empty;
    public string UseLabel { get; init; } = string.Empty;
    public string LastRunLabel { get; init; } = string.Empty;
}

/// <summary>One recent run of a workflow.</summary>
public sealed class AnalyticsWorkflowRecentRunItem
{
    public string WorkflowName { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string StatusLabel { get; init; } = string.Empty;
    public string TimeLabel { get; init; } = string.Empty;
    public string PreviewText { get; init; } = string.Empty;
}

/// <summary>The stored summary of one conversation.</summary>
public sealed class AnalyticsConversationSummaryItem
{
    public long ConversationId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string CoverageLabel { get; init; } = string.Empty;
    public string GeneratedAtLabel { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string StatusLabel { get; init; } = string.Empty;
    public string PreviewText { get; init; } = string.Empty;
    public IReadOnlyList<string> KeyPoints { get; init; } = [];
}

/// <summary>A theme that runs through several conversations.</summary>
public sealed class AnalyticsThemeItem
{
    public string Name { get; init; } = string.Empty;
    public string PreviewText { get; init; } = string.Empty;
    public string DetailLabel { get; init; } = string.Empty;
    public string LastActiveLabel { get; init; } = string.Empty;
    public string ConversationsLabel { get; init; } = string.Empty;

    /// <summary>Active conversations per day, or null while none have been counted.</summary>
    public ActivityStrip? Strip { get; init; }
}

/// <summary>A past message that matches what the user is looking for.</summary>
public sealed class AnalyticsConversationRecallItem
{
    public long ConversationId { get; init; }
    public string ConversationTitle { get; init; } = string.Empty;
    public string SourceLabel { get; init; } = string.Empty;
    public string SimilarityLabel { get; init; } = string.Empty;
    public string PreviewText { get; init; } = string.Empty;
}
