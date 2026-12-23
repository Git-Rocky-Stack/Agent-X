using System.Globalization;
using System.Text;
using AgentX.App.Helpers;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Analytics;
using AgentX.Core.Services.Analytics.Models;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Plugins;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Sync.Models;
using AgentX.Core.Services.Workflows;
using Serilog;

namespace AgentX.App.Services;

/// <summary>
/// Reads the state of the app's background work into one snapshot. The text is written in the
/// user's language; each status also carries an <see cref="OperationsStatusKind"/> so that logic
/// and status colors never read the text. An area that could not be read says so: it is never
/// shown as empty or healthy.
/// </summary>
public sealed class OperationsOverviewService : IOperationsOverviewService
{
    /// <summary>How many of its latest items an area lists.</summary>
    private const int ListedItems = 3;

    private readonly IAnalyticsService _analyticsService;
    private readonly IDocumentService _documentService;
    private readonly IInboxService _inboxService;
    private readonly IPluginService _pluginService;
    private readonly ISyncService _syncService;
    private readonly IWorkflowService _workflowService;
    private readonly ILocalizationService _localization;
    private readonly ILogger _log;

    public OperationsOverviewService(
        IAnalyticsService analyticsService,
        IDocumentService documentService,
        IInboxService inboxService,
        IPluginService pluginService,
        ISyncService syncService,
        IWorkflowService workflowService,
        ILocalizationService localization,
        ILogger logger)
    {
        _analyticsService = analyticsService ?? throw new ArgumentNullException(nameof(analyticsService));
        _documentService = documentService ?? throw new ArgumentNullException(nameof(documentService));
        _inboxService = inboxService ?? throw new ArgumentNullException(nameof(inboxService));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _syncService = syncService ?? throw new ArgumentNullException(nameof(syncService));
        _workflowService = workflowService ?? throw new ArgumentNullException(nameof(workflowService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _log = logger?.ForContext<OperationsOverviewService>()
               ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<OperationsOverviewSnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        var conversationTask = ReadAsync(
            () => _analyticsService.GetConversationIntelligenceAsync(maxRecent: ListedItems, ct),
            "conversation summaries");
        var workflowTask = ReadAsync(
            () => _analyticsService.GetWorkflowIntelligenceOverviewAsync(
                maxRecentRuns: ListedItems,
                maxTopWorkflows: 1,
                recentActivityDays: 30,
                ct),
            "workflow runs");
        var inboxTask = ReadAsync(() => _inboxService.GetPendingCountAsync(), "inbox count");
        var withoutPreviewTask = ReadAsync(() => _inboxService.GetWithoutPreviewCountAsync(), "inbox previews");
        var pendingItemsTask = ReadAsync(
            () => _inboxService.GetAllItemsAsync(statusFilter: "pending", skip: 0, take: ListedItems),
            "waiting inbox items");
        var importedItemsTask = ReadAsync(
            () => _inboxService.GetAllItemsAsync(statusFilter: "accepted", skip: 0, take: 8),
            "recently imported documents");
        var syncConfigTask = ReadAsync(() => _syncService.GetConfigurationAsync(), "sync configuration");
        var syncHistoryTask = ReadAsync(() => _syncService.GetSyncHistoryAsync(ListedItems), "sync history");
        var pluginTask = ReadAsync(() => _pluginService.GetInstalledPluginsAsync(), "plugins");
        var workflowListTask = ReadAsync(() => _workflowService.GetAllWorkflowsAsync(), "workflow list");

        await Task.WhenAll(
            conversationTask,
            workflowTask,
            inboxTask,
            withoutPreviewTask,
            pendingItemsTask,
            importedItemsTask,
            syncConfigTask,
            syncHistoryTask,
            pluginTask,
            workflowListTask).ConfigureAwait(false);

        var conversation = await conversationTask.ConfigureAwait(false);
        var workflow = await workflowTask.ConfigureAwait(false);
        var pendingCount = await inboxTask.ConfigureAwait(false);
        var pendingItems = (await pendingItemsTask.ConfigureAwait(false)).Value ?? [];
        var importedItems = (await importedItemsTask.ConfigureAwait(false)).Value ?? [];
        var syncConfig = await syncConfigTask.ConfigureAwait(false);
        var syncHistory = (await syncHistoryTask.ConfigureAwait(false)).Value ?? [];
        var plugins = await pluginTask.ConfigureAwait(false);
        var workflows = await workflowListTask.ConfigureAwait(false);

        return new OperationsOverviewSnapshot
        {
            ConversationIntelligence = conversation is { IsRead: true, Value: { } summaries }
                ? BuildConversationIntelligenceCard(summaries)
                : NotRead(),
            SyncHealth = syncConfig.IsRead ? BuildSyncHealthCard(syncConfig.Value, _syncService.Status) : NotRead(),
            IngestionBacklog = pendingCount.IsRead ? BuildIngestionBacklogCard(pendingCount.Value) : NotRead(),
            WorkflowActivity = workflow is { IsRead: true, Value: { } runs } && workflows is { IsRead: true, Value: { } list }
                ? BuildWorkflowCard(runs, list.Count)
                : NotRead(),
            Connectors = plugins is { IsRead: true, Value: { } installed } ? BuildConnectorCard(installed) : NotRead(),
            RecentConversationSummaries = BuildConversationPreviews(conversation.Value),
            RecentSyncPasses = BuildSyncPreviews(syncHistory),
            InboxItemsWithoutPreview = (await withoutPreviewTask.ConfigureAwait(false)).Value,
            PendingInboxItems = BuildInboxPreviews(pendingItems),
            RecentImportedDocuments = await BuildImportedDocumentPreviewsAsync(importedItems, ct).ConfigureAwait(false),
            RecentWorkflowRuns = BuildWorkflowRunPreviews(workflow.Value),
            ConnectorPreviews = BuildConnectorPreviews(plugins.Value ?? [])
        };
    }

    /// <summary>What a source answered, or that it did not.</summary>
    private readonly record struct Reading<T>(bool IsRead, T? Value);

    private async Task<Reading<T>> ReadAsync<T>(Func<Task<T>> read, string source)
    {
        try
        {
            return new Reading<T>(true, await read().ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations overview: failed to read {Source}", source);
            return new Reading<T>(false, default);
        }
    }

    private OperationsCardSnapshot NotRead() => new()
    {
        Status = _localization.GetString("Ops_NotRead"),
        StatusKind = OperationsStatusKind.NotRead
    };

    private OperationsCardSnapshot BuildConversationIntelligenceCard(ConversationIntelligenceOverview overview)
    {
        var (status, statusKind) = overview.PendingRefreshes > 0
            ? (_localization.GetString("Ops_SummariesWaiting", overview.PendingRefreshes), OperationsStatusKind.SummariesWaiting)
            : overview.SummarizedConversations > 0
                ? (_localization.GetString("Ops_SummariesCurrent"), OperationsStatusKind.SummariesCurrent)
                : (_localization.GetString("Ops_SummariesNone"), OperationsStatusKind.SummariesNone);

        return new OperationsCardSnapshot
        {
            Count = overview.SummarizedConversations,
            Status = status,
            StatusKind = statusKind,
            Detail = overview.SummarizedConversations > 0
                ? _localization.GetString("Ops_SummariesWritten", overview.SummarizedConversations)
                : string.Empty
        };
    }

    private IReadOnlyList<OperationsConversationPreview> BuildConversationPreviews(ConversationIntelligenceOverview? overview) =>
        (overview?.RecentSummaries ?? [])
            .Take(ListedItems)
            .Select(summary =>
            {
                var (status, statusKind) = summary.HasRefreshError
                    ? (_localization.GetString("Ops_SummaryRefreshError"), OperationsStatusKind.SummaryRefreshError)
                    : summary.IsStale
                        ? (_localization.GetString("Ops_SummaryStale"), OperationsStatusKind.SummaryStale)
                        : summary.PendingMessageCount > 0
                            ? (_localization.GetString("Ops_SummaryPending", summary.PendingMessageCount),
                                OperationsStatusKind.SummaryPending)
                            : (_localization.GetString("Ops_SummaryCurrent"), OperationsStatusKind.SummaryCurrent);

                return new OperationsConversationPreview
                {
                    ConversationId = summary.ConversationId,
                    Title = string.IsNullOrWhiteSpace(summary.Title)
                        ? _localization.GetString("Ops_SummaryUntitled")
                        : summary.Title,
                    Status = status,
                    StatusKind = statusKind,
                    When = FormatHelper.TimeAgoWithMonths(summary.GeneratedAt),
                    Detail = OnOneLine(summary.PreviewText)
                };
            })
            .ToArray();

    private OperationsCardSnapshot BuildSyncHealthCard(SyncConfiguration? config, SyncStatus status)
    {
        if (config is null || string.IsNullOrWhiteSpace(config.SyncFolderPath))
        {
            return new OperationsCardSnapshot
            {
                Status = _localization.GetString("Ops_SyncOff"),
                StatusKind = OperationsStatusKind.SyncNotConfigured,
                Detail = _localization.GetString("Ops_SyncSetupHint")
            };
        }

        var (syncStatus, statusKind) = status.SyncState switch
        {
            SyncState.Syncing => (_localization.GetString("Ops_SyncStatusRunning"), OperationsStatusKind.SyncRunning),
            SyncState.Conflict => (_localization.GetString("Ops_SyncStatusConflict"), OperationsStatusKind.SyncConflict),
            SyncState.Error => (_localization.GetString("Ops_SyncStatusError"), OperationsStatusKind.SyncError),
            _ when status.PendingChanges > 0 => (
                _localization.GetString("Ops_SyncChangesPending", status.PendingChanges),
                OperationsStatusKind.SyncChangesPending),
            _ => (_localization.GetString("Ops_SyncStandingBy"), OperationsStatusKind.SyncStandingBy)
        };

        var detail = statusKind == OperationsStatusKind.SyncError
            ? _localization.GetString("Ops_SyncErrorHint")
            : config.SyncScope == SyncScope.SelectedCollections
                ? _localization.GetString("Ops_SyncScopeSelected")
                : _localization.GetString("Ops_SyncScopeFull");

        return new OperationsCardSnapshot
        {
            Status = syncStatus,
            StatusKind = statusKind,
            Detail = detail
        };
    }

    private IReadOnlyList<OperationsSyncPreview> BuildSyncPreviews(IReadOnlyList<SyncLogEntity> history) =>
        history
            .Take(ListedItems)
            .Select(entry =>
            {
                var (status, statusKind) = !entry.IsSuccess
                    ? (_localization.GetString("Sync_HistoryStatusFailed"), OperationsStatusKind.SyncPassFailed)
                    : entry.ConflictsDetected > 0
                        ? (_localization.GetString("Ops_SyncPassConflicts", entry.ConflictsDetected),
                            OperationsStatusKind.SyncPassConflicts)
                        : (_localization.GetString("Sync_HistoryStatusSuccess"), OperationsStatusKind.SyncPassSucceeded);

                return new OperationsSyncPreview
                {
                    SyncLogId = entry.Id,
                    Title = BuildSyncPassTitle(entry.Direction),
                    Status = status,
                    StatusKind = statusKind,
                    When = FormatHelper.TimeAgoWithMonths(entry.SyncedAt),
                    Detail = !entry.IsSuccess && !string.IsNullOrWhiteSpace(entry.ErrorMessage)
                        ? OnOneLine(entry.ErrorMessage)
                        : Join(
                            _localization.GetString("Ops_SyncPassChanges", entry.ChangesApplied),
                            _localization.GetString("Ops_Took", FormatDuration(entry.DurationMs)))
                };
            })
            .ToArray();

    /// <summary>"Import" or "Export"; a direction the sync service does not write is named as stored.</summary>
    private string BuildSyncPassTitle(string direction) => direction.Trim().ToLowerInvariant() switch
    {
        "import" => _localization.GetString("Sync_HistoryDirectionImport"),
        "export" => _localization.GetString("Sync_HistoryDirectionExport"),
        _ => ToTitleCase(direction)
    };

    private OperationsCardSnapshot BuildIngestionBacklogCard(int pendingCount) => pendingCount > 0
        ? new OperationsCardSnapshot
        {
            Count = pendingCount,
            Status = _localization.GetString("Ops_BacklogWaiting", pendingCount),
            StatusKind = OperationsStatusKind.BacklogWaiting
        }
        : new OperationsCardSnapshot
        {
            Status = _localization.GetString("Ops_BacklogClear"),
            StatusKind = OperationsStatusKind.BacklogClear,
            Detail = _localization.GetString("Ops_BacklogHint")
        };

    private IReadOnlyList<OperationsInboxPreview> BuildInboxPreviews(IReadOnlyList<InboxItemEntity> items) =>
        items
            .Take(ListedItems)
            .Select(item => new OperationsInboxPreview
            {
                ItemId = item.Id,
                Title = string.IsNullOrWhiteSpace(item.FileName)
                    ? _localization.GetString("Ops_InboxUntitled")
                    : item.FileName,
                Detail = Join(
                    DescribeSource(item),
                    DescribeFileType(item.FileType),
                    string.IsNullOrWhiteSpace(item.SuggestedCollectionName)
                        ? null
                        : _localization.GetString("Ops_InboxSuggestedFor", item.SuggestedCollectionName),
                    FormatHelper.TimeAgoWithMonths(item.AddedAt))
            })
            .ToArray();

    private async Task<IReadOnlyList<OperationsImportedDocumentPreview>> BuildImportedDocumentPreviewsAsync(
        IReadOnlyList<InboxItemEntity> items,
        CancellationToken ct)
    {
        var candidates = items
            .Where(item => item.DocumentId is > 0)
            .OrderByDescending(item => item.ProcessedAt ?? item.AddedAt)
            .Take(ListedItems);

        var previews = await Task
            .WhenAll(candidates.Select(item => BuildImportedDocumentPreviewAsync(item, ct)))
            .ConfigureAwait(false);
        return previews.OfType<OperationsImportedDocumentPreview>().ToArray();
    }

    /// <summary>
    /// The state of one imported document, or null when the vault no longer has it or it could not
    /// be read: there is nothing to open or to index again then.
    /// </summary>
    private async Task<OperationsImportedDocumentPreview?> BuildImportedDocumentPreviewAsync(
        InboxItemEntity item,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var documentId = item.DocumentId!.Value;
        var reading = await ReadAsync(() => _documentService.GetDocumentAsync(documentId), "imported document")
            .ConfigureAwait(false);
        if (reading.Value is not { } document)
        {
            return null;
        }

        var (health, healthStatus) = DescribeHealth(document);

        return new OperationsImportedDocumentPreview
        {
            DocumentId = documentId,
            Title = string.IsNullOrWhiteSpace(item.FileName)
                ? _localization.GetString("Ops_ImportedUntitled")
                : item.FileName,
            Health = health,
            HealthStatus = healthStatus,
            When = health == OperationsDocumentHealth.Searchable && document.LastIndexedAt is { } indexedAt
                ? FormatHelper.TimeAgoWithMonths(indexedAt)
                : string.Empty,
            Detail = health == OperationsDocumentHealth.NeedsAttention && !string.IsNullOrWhiteSpace(document.IndexingError)
                ? OnOneLine(document.IndexingError)
                : Join(
                    DescribeSource(item),
                    DescribeFileType(item.FileType),
                    string.IsNullOrWhiteSpace(item.SuggestedCollectionName)
                        ? null
                        : _localization.GetString("Ops_ImportedToCollection", item.SuggestedCollectionName))
        };
    }

    private (OperationsDocumentHealth Health, string Status) DescribeHealth(DocumentEntity document) =>
        document switch
        {
            { IndexingStatus: "completed", ChunkCount: > 0 } =>
                (OperationsDocumentHealth.Searchable, _localization.GetString("Ops_HealthSearchable")),
            { IndexingStatus: "pending" } =>
                (OperationsDocumentHealth.Processing, _localization.GetString("Ops_HealthQueued")),
            { IndexingStatus: "processing" } =>
                (OperationsDocumentHealth.Processing, _localization.GetString("Ops_HealthIndexing")),
            _ => (OperationsDocumentHealth.NeedsAttention, _localization.GetString("Ops_HealthNotSearchable"))
        };

    private OperationsCardSnapshot BuildWorkflowCard(WorkflowIntelligenceOverview overview, int workflowCount)
    {
        if (overview.TotalRuns == 0)
        {
            return workflowCount > 0
                ? new OperationsCardSnapshot
                {
                    Status = _localization.GetString("Ops_WorkflowsNotRun"),
                    StatusKind = OperationsStatusKind.WorkflowsNotRun
                }
                : new OperationsCardSnapshot
                {
                    Status = _localization.GetString("Ops_WorkflowsNone"),
                    StatusKind = OperationsStatusKind.WorkflowsNone,
                    Detail = _localization.GetString("Ops_WorkflowsNoneHint")
                };
        }

        var runsToReview = overview.RecentRuns
            .Take(ListedItems)
            .Count(run => NormalizeWorkflowStatus(run.Status).Kind.NeedsReview());
        var hasOutcomes = overview.SuccessfulRuns + overview.FailedOrCancelledRuns > 0;

        return new OperationsCardSnapshot
        {
            Count = overview.TotalRuns,
            Status = runsToReview > 0
                ? _localization.GetString("Ops_WorkflowRunsToReview", runsToReview)
                : _localization.GetString("Ops_WorkflowRunsFine"),
            StatusKind = runsToReview > 0 ? OperationsStatusKind.WorkflowRunsToReview : OperationsStatusKind.WorkflowRunsFine,
            Detail = Join(
                _localization.GetString("Ops_WorkflowRuns", Figures.Grouped(overview.TotalRuns)),
                hasOutcomes
                    ? _localization.GetString("Ops_WorkflowSuccessRate", Figures.Percent(overview.SuccessRate))
                    : null,
                overview.AverageRunDurationMs > 0
                    ? _localization.GetString("Ops_WorkflowAverage", FormatDuration(overview.AverageRunDurationMs))
                    : null)
        };
    }

    private IReadOnlyList<OperationsWorkflowRunPreview> BuildWorkflowRunPreviews(WorkflowIntelligenceOverview? overview) =>
        (overview?.RecentRuns ?? [])
            .Take(ListedItems)
            .Select(run =>
            {
                var (status, statusKind) = NormalizeWorkflowStatus(run.Status);

                return new OperationsWorkflowRunPreview
                {
                    WorkflowId = run.WorkflowId,
                    RunId = run.WorkflowRunId,
                    Title = string.IsNullOrWhiteSpace(run.WorkflowName)
                        ? _localization.GetString("Ops_RunUntitled")
                        : run.WorkflowName,
                    Status = status,
                    StatusKind = statusKind,
                    When = FormatHelper.TimeAgoWithMonths(run.CompletedAt ?? run.StartedAt),
                    Detail = !string.IsNullOrWhiteSpace(run.PreviewText)
                        ? OnOneLine(run.PreviewText)
                        : run.DurationMs is { } duration
                            ? _localization.GetString("Ops_Took", FormatDuration(duration))
                            : string.Empty
                };
            })
            .ToArray();

    private OperationsCardSnapshot BuildConnectorCard(IReadOnlyList<PluginEntity> plugins)
    {
        if (plugins.Count == 0)
        {
            return new OperationsCardSnapshot
            {
                Status = _localization.GetString("Ops_NoPluginsInstalled"),
                StatusKind = OperationsStatusKind.NoPluginsInstalled,
                Detail = _localization.GetString("Ops_NoPluginsHint")
            };
        }

        var enabledConnectors = plugins.Count(plugin => plugin.IsEnabled && IsPluginType(plugin, PluginType.DataConnector));
        var enabledPlugins = plugins.Count(plugin => plugin.IsEnabled);

        var (status, statusKind) = enabledConnectors > 0
            ? (_localization.GetString("Ops_ConnectorsEnabled", enabledConnectors), OperationsStatusKind.ConnectorsEnabled)
            : enabledPlugins > 0
                ? (_localization.GetString("Ops_PluginsEnabled", enabledPlugins), OperationsStatusKind.PluginsEnabled)
                : (_localization.GetString("Ops_NoPluginsEnabled"), OperationsStatusKind.NoPluginsEnabled);

        return new OperationsCardSnapshot
        {
            Count = plugins.Count,
            Status = status,
            StatusKind = statusKind
        };
    }

    private IReadOnlyList<OperationsConnectorPreview> BuildConnectorPreviews(IReadOnlyList<PluginEntity> plugins) =>
        plugins
            .OrderByDescending(plugin => plugin.IsEnabled)
            .ThenByDescending(plugin => plugin.LastActivatedAt ?? plugin.InstalledAt)
            .ThenBy(plugin => plugin.Name)
            .Take(ListedItems)
            .Select(plugin => new OperationsConnectorPreview
            {
                PluginId = plugin.Id,
                IsEnabled = plugin.IsEnabled,
                CanEnableFromOperations = !plugin.IsEnabled && IsPluginType(plugin, PluginType.DataConnector),
                Title = string.IsNullOrWhiteSpace(plugin.Name)
                    ? plugin.PluginId
                    : plugin.Name,
                Status = plugin.IsEnabled
                    ? _localization.GetString("Ops_ConnectorEnabled")
                    : _localization.GetString("Ops_ConnectorDisabled"),
                StatusKind = plugin.IsEnabled
                    ? OperationsStatusKind.ConnectorEnabled
                    : OperationsStatusKind.ConnectorDisabled,
                Detail = BuildConnectorDetail(plugin)
            })
            .ToArray();

    private string BuildConnectorDetail(PluginEntity plugin)
    {
        var pluginType = FormatPluginType(plugin.PluginType);

        return string.IsNullOrWhiteSpace(plugin.Description)
            ? Join(pluginType, _localization.GetString("Ops_ConnectorVersion", plugin.Version))
            : _localization.GetString("Ops_ConnectorDetailDescription", pluginType, OnOneLine(plugin.Description));
    }

    private static bool IsPluginType(PluginEntity plugin, PluginType expectedType) =>
        string.Equals(plugin.PluginType, expectedType.ToString(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The category or type the item's connector recorded; null when it names neither.</summary>
    private static string? DescribeSource(InboxItemEntity item) =>
        !string.IsNullOrWhiteSpace(item.SourceCategory) ? ToTitleCase(item.SourceCategory)
        : !string.IsNullOrWhiteSpace(item.SourceType) ? ToTitleCase(item.SourceType)
        : null;

    /// <summary>"PDF" for a file extension, "Email Message" for a connector's own type.</summary>
    private static string? DescribeFileType(string? fileType) =>
        string.IsNullOrWhiteSpace(fileType) ? null
        : fileType.TrimStart('.') is { Length: <= 4 } extension ? extension.ToUpperInvariant()
        : ToTitleCase(fileType);

    /// <summary>
    /// A run's status in the user's language. A status the workflow engine does not write is shown
    /// as stored and colored from its text.
    /// </summary>
    private (string Label, OperationsStatusKind Kind) NormalizeWorkflowStatus(string status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return (_localization.GetString("Ops_RunRecorded"), OperationsStatusKind.RunRecorded);
        }

        return status.ToLowerInvariant() switch
        {
            "completed" or "success" => (_localization.GetString("Ops_RunCompleted"), OperationsStatusKind.RunCompleted),
            "failed" => (_localization.GetString("Ops_RunFailed"), OperationsStatusKind.RunFailed),
            "cancelled" or "canceled" => (_localization.GetString("Ops_RunCancelled"), OperationsStatusKind.RunCancelled),
            "running" => (_localization.GetString("Ops_RunRunning"), OperationsStatusKind.RunRunning),
            "pending" => (_localization.GetString("Ops_RunPending"), OperationsStatusKind.RunPending),
            _ => (ToTitleCase(status), OperationsStatusKind.Other)
        };
    }

    private string FormatPluginType(string pluginType)
    {
        if (string.IsNullOrWhiteSpace(pluginType))
        {
            return _localization.GetString("Ops_PluginTypePlugin");
        }

        return pluginType switch
        {
            "DataConnector" => _localization.GetString("Ops_PluginTypeConnector"),
            "WorkflowStep" => _localization.GetString("Ops_PluginTypeWorkflowStep"),
            _ => ToTitleCase(pluginType)
        };
    }

    private static string ToTitleCase(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value
            .Replace('-', ' ')
            .Replace('_', ' ');

        var builder = new StringBuilder(normalized.Length + 8);
        for (var i = 0; i < normalized.Length; i++)
        {
            var current = normalized[i];
            var hasPrevious = i > 0;
            var previous = hasPrevious ? normalized[i - 1] : '\0';
            if (hasPrevious &&
                char.IsUpper(current) &&
                !char.IsWhiteSpace(previous) &&
                !char.IsUpper(previous))
            {
                builder.Append(' ');
            }

            builder.Append(current);
        }

        return string.Join(
            ' ',
            builder.ToString()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(word => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()));
    }

    /// <summary>The text without its line breaks; the page cuts it to the lines it has.</summary>
    private static string OnOneLine(string? value) => (value ?? string.Empty).ReplaceLineEndings(" ").Trim();

    /// <summary>Lists the parts that say something, with the separator of the user's language.</summary>
    private string Join(params string?[] parts) =>
        string.Join(
            _localization.GetString("Ops_SummarySeparator"),
            parts.Where(part => !string.IsNullOrWhiteSpace(part)));

    private string FormatDuration(double milliseconds)
    {
        if (milliseconds >= 60_000)
        {
            return _localization.GetString(
                "Ops_DurationMinutes", (milliseconds / 60_000.0).ToString("F1", CultureInfo.CurrentCulture));
        }

        if (milliseconds >= 1_000)
        {
            return _localization.GetString(
                "Ops_DurationSeconds", (milliseconds / 1_000.0).ToString("F0", CultureInfo.CurrentCulture));
        }

        return _localization.GetString("Ops_DurationMilliseconds", milliseconds.ToString("F0", CultureInfo.CurrentCulture));
    }
}
