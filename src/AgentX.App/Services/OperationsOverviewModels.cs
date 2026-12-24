namespace AgentX.App.Services;

/// <summary>
/// The state of the app's background work in five areas, read once for the Operations page and
/// the Dashboard. What needs attention is decided here, so that both pages agree.
/// </summary>
public sealed record OperationsOverviewSnapshot
{
    public OperationsCardSnapshot ConversationIntelligence { get; init; } = new();
    public OperationsCardSnapshot SyncHealth { get; init; } = new();
    public OperationsCardSnapshot IngestionBacklog { get; init; } = new();

    /// <summary>Waiting items that have no preview yet; the others gain nothing from another run.</summary>
    public int InboxItemsWithoutPreview { get; init; }

    /// <summary>
    /// Documents that cannot be searched and are not on their way to be: the indexer is done with
    /// them, or never got them. Zero when the counts could not be read.
    /// </summary>
    public int UnindexedDocuments { get; init; }

    /// <summary>The vault was read and holds nothing yet.</summary>
    public bool VaultIsEmpty { get; init; }

    public OperationsCardSnapshot WorkflowActivity { get; init; } = new();
    public OperationsCardSnapshot Connectors { get; init; } = new();
    public IReadOnlyList<OperationsConversationPreview> RecentConversationSummaries { get; init; } = Array.Empty<OperationsConversationPreview>();
    public IReadOnlyList<OperationsSyncPreview> RecentSyncPasses { get; init; } = Array.Empty<OperationsSyncPreview>();
    public IReadOnlyList<OperationsInboxPreview> PendingInboxItems { get; init; } = Array.Empty<OperationsInboxPreview>();
    public IReadOnlyList<OperationsImportedDocumentPreview> RecentImportedDocuments { get; init; } = Array.Empty<OperationsImportedDocumentPreview>();
    public IReadOnlyList<OperationsWorkflowRunPreview> RecentWorkflowRuns { get; init; } = Array.Empty<OperationsWorkflowRunPreview>();
    public IReadOnlyList<OperationsConnectorPreview> ConnectorPreviews { get; init; } = Array.Empty<OperationsConnectorPreview>();

    /// <summary>Conversations have no summary, or one that is out of date.</summary>
    public bool SummariesNeedAttention => ConversationIntelligence.StatusKind == OperationsStatusKind.SummariesWaiting;

    /// <summary>Sync is set up and its last pass failed or met a conflict. Not having set it up is no fault.</summary>
    public bool SyncNeedsAttention =>
        SyncHealth.StatusKind is OperationsStatusKind.SyncConflict or OperationsStatusKind.SyncError;

    public bool SyncIsOff => SyncHealth.StatusKind == OperationsStatusKind.SyncNotConfigured;

    /// <summary>The first recently imported document that cannot be searched.</summary>
    public OperationsImportedDocumentPreview? DocumentToIndex =>
        RecentImportedDocuments.FirstOrDefault(preview => preview.CanRetryIndexingFromOperations);

    /// <summary>Items wait in the Smart Inbox to be sorted.</summary>
    public bool InboxNeedsAttention => IngestionBacklog.Count > 0;

    /// <summary>Documents in the vault cannot be searched.</summary>
    public bool VaultNeedsAttention => UnindexedDocuments > 0 || DocumentToIndex is not null;

    /// <summary>The latest run that failed or was cancelled.</summary>
    public OperationsWorkflowRunPreview? RunToReview =>
        RecentWorkflowRuns.FirstOrDefault(preview => preview is { WorkflowId: > 0, RunId: > 0, NeedsReview: true });

    /// <summary>The first installed connector that is switched off.</summary>
    public OperationsConnectorPreview? ConnectorToEnable =>
        ConnectorPreviews.FirstOrDefault(preview => preview is { PluginId: > 0, CanEnableFromOperations: true });
}

/// <summary>
/// Which status an operations card or preview reports. The status text is written in the
/// user's language, so logic and status colors read this instead of the text.
/// </summary>
public enum OperationsStatusKind
{
    /// <summary>No status, or one taken from the data itself (a source name, an unrecognized run status).</summary>
    Other,

    /// <summary>The area could not be read, so nothing is known about it.</summary>
    NotRead,

    // Conversation summaries: the area, then one summary
    SummariesWaiting,
    SummariesCurrent,
    SummariesNone,
    SummaryRefreshError,
    SummaryStale,
    SummaryPending,
    SummaryCurrent,

    // Sync: the area, then one pass of its history
    SyncNotConfigured,
    SyncRunning,
    SyncConflict,
    SyncError,
    SyncChangesPending,
    SyncStandingBy,
    SyncPassFailed,
    SyncPassConflicts,
    SyncPassSucceeded,

    // Smart Inbox
    BacklogWaiting,
    BacklogClear,

    // Workflows: the area, then one run
    WorkflowRunsToReview,
    WorkflowRunsFine,
    WorkflowsNotRun,
    WorkflowsNone,
    RunCompleted,
    RunFailed,
    RunCancelled,
    RunRunning,
    RunPending,
    RunRecorded,

    // Connectors and plugins: the area, then one plugin
    ConnectorsEnabled,
    PluginsEnabled,
    NoPluginsEnabled,
    NoPluginsInstalled,
    ConnectorEnabled,
    ConnectorDisabled,
}

/// <summary>How far an imported document got on its way to being searchable.</summary>
public enum OperationsDocumentHealth
{
    None,
    Searchable,
    Processing,
    NeedsAttention,
}

/// <summary>
/// The lamp colors of the operations statuses, as the tone tokens StatusLamp reads, so that the
/// colors are the same in every language: green is healthy, amber is waiting, red is a fault, and
/// a dark lamp is something switched off, empty or not there yet. A status taken from the data is
/// its own token and resolves from its text.
/// </summary>
public static class OperationsStatusTones
{
    private const string SuccessToken = "success";
    private const string WarningToken = "pending";
    private const string DangerToken = "failed";
    private const string InfoToken = "running";
    private const string NeutralToken = "idle";

    public static string TokenFor(OperationsStatusKind kind, string status) => kind switch
    {
        OperationsStatusKind.NotRead
            or OperationsStatusKind.SummariesWaiting
            or OperationsStatusKind.SummaryStale
            or OperationsStatusKind.SummaryPending
            or OperationsStatusKind.BacklogWaiting
            or OperationsStatusKind.SyncConflict
            or OperationsStatusKind.SyncChangesPending
            or OperationsStatusKind.SyncPassConflicts
            or OperationsStatusKind.WorkflowRunsToReview
            or OperationsStatusKind.RunCancelled
            or OperationsStatusKind.RunPending => WarningToken,

        OperationsStatusKind.SummariesCurrent
            or OperationsStatusKind.SummaryCurrent
            or OperationsStatusKind.SyncStandingBy
            or OperationsStatusKind.SyncPassSucceeded
            or OperationsStatusKind.BacklogClear
            or OperationsStatusKind.WorkflowRunsFine
            or OperationsStatusKind.RunCompleted
            or OperationsStatusKind.ConnectorsEnabled
            or OperationsStatusKind.PluginsEnabled
            or OperationsStatusKind.ConnectorEnabled => SuccessToken,

        OperationsStatusKind.SyncError
            or OperationsStatusKind.SummaryRefreshError
            or OperationsStatusKind.SyncPassFailed
            or OperationsStatusKind.RunFailed => DangerToken,

        OperationsStatusKind.RunRunning or OperationsStatusKind.SyncRunning => InfoToken,

        OperationsStatusKind.Other => status,

        _ => NeutralToken,
    };

    /// <summary>A run that failed or was cancelled is worth reviewing.</summary>
    public static bool NeedsReview(this OperationsStatusKind kind) =>
        kind is OperationsStatusKind.RunFailed or OperationsStatusKind.RunCancelled;

    public static string TokenFor(OperationsDocumentHealth health, string healthStatus) => health switch
    {
        OperationsDocumentHealth.Searchable => SuccessToken,
        OperationsDocumentHealth.Processing => WarningToken,
        OperationsDocumentHealth.NeedsAttention => DangerToken,
        _ => healthStatus,
    };
}

/// <summary>
/// UI-ready summary of one operations signal.
/// </summary>
public sealed record OperationsCardSnapshot
{
    /// <summary>
    /// How many there are: conversations with a summary, waiting inbox items, workflow runs or
    /// installed plugins. Sync counts nothing.
    /// </summary>
    public int Count { get; init; }

    public string Status { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;

    /// <summary>Which status <see cref="Status"/> words.</summary>
    public OperationsStatusKind StatusKind { get; init; }

    /// <summary>The tone token the lamp is colored with.</summary>
    public string StatusToneToken => OperationsStatusTones.TokenFor(StatusKind, Status);
}

public sealed record OperationsConversationPreview
{
    public long ConversationId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    /// <summary>How long ago it was, shown beside the status.</summary>
    public string When { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public OperationsStatusKind StatusKind { get; init; }

    /// <summary>The tone token the lamp is colored with.</summary>
    public string StatusToneToken => OperationsStatusTones.TokenFor(StatusKind, Status);
}

public sealed record OperationsSyncPreview
{
    public long SyncLogId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    /// <summary>How long ago it was, shown beside the status.</summary>
    public string When { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public OperationsStatusKind StatusKind { get; init; }

    /// <summary>The tone token the lamp is colored with.</summary>
    public string StatusToneToken => OperationsStatusTones.TokenFor(StatusKind, Status);
}

public sealed record OperationsInboxPreview
{
    public long ItemId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
}

public sealed record OperationsImportedDocumentPreview
{
    public long DocumentId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string HealthStatus { get; init; } = string.Empty;

    /// <summary>How long ago the document was indexed; empty while it cannot be searched.</summary>
    public string When { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;

    /// <summary>Which health <see cref="HealthStatus"/> words.</summary>
    public OperationsDocumentHealth Health { get; init; }

    /// <summary>The tone token the lamp is colored with.</summary>
    public string HealthToneToken => OperationsStatusTones.TokenFor(Health, HealthStatus);
    public bool CanRetryIndexingFromOperations =>
        DocumentId > 0 &&
        Health == OperationsDocumentHealth.NeedsAttention;
}

public sealed record OperationsWorkflowRunPreview
{
    public long WorkflowId { get; init; }
    public long RunId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    /// <summary>How long ago it was, shown beside the status.</summary>
    public string When { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public OperationsStatusKind StatusKind { get; init; }

    /// <summary>The tone token the lamp is colored with.</summary>
    public string StatusToneToken => OperationsStatusTones.TokenFor(StatusKind, Status);

    public bool NeedsReview => StatusKind.NeedsReview();
}

public sealed record OperationsConnectorPreview
{
    public long PluginId { get; init; }
    public bool IsEnabled { get; init; }
    public bool CanEnableFromOperations { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public OperationsStatusKind StatusKind { get; init; }

    /// <summary>The tone token the lamp is colored with.</summary>
    public string StatusToneToken => OperationsStatusTones.TokenFor(StatusKind, Status);
}
