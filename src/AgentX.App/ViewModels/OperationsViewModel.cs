using AgentX.App.Services;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

public partial class OperationsViewModel : ObservableObject, IDisposable
{
    private readonly IOperationsActionService _operationsActionService;
    private readonly IOperationsDrillInService _operationsDrillInService;
    private readonly IOperationsOverviewService _operationsOverviewService;
    private readonly ILocalizationService _localization;
    private readonly ILogger _log;

    [ObservableProperty] private bool _isLoading;

    /// <summary>
    /// True once the areas have been read. Until then, and after a failed read, the page shows
    /// none of them: "sync is off" or "queue clear" would be a guess.
    /// </summary>
    [ObservableProperty] private bool _hasSnapshot;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private bool _isEnablingConnector;
    [ObservableProperty] private bool _isReindexingImportedDocument;
    [ObservableProperty] private bool _hasActionMessage;
    [ObservableProperty] private string _actionMessage = string.Empty;
    [ObservableProperty] private bool _hasActionError;
    [ObservableProperty] private string _actionErrorMessage = string.Empty;

    [ObservableProperty] private string _summaryHeadline = string.Empty;
    [ObservableProperty] private string _summaryDetail = string.Empty;
    [ObservableProperty] private IReadOnlyList<NextStep> _nextSteps = Array.Empty<NextStep>();

    [ObservableProperty] private OperationsCardSnapshot _conversationIntelligence = new();
    [ObservableProperty] private OperationsCardSnapshot _syncHealth = new();
    [ObservableProperty] private OperationsCardSnapshot _ingestionBacklog = new();
    [ObservableProperty] private OperationsCardSnapshot _workflowActivity = new();
    [ObservableProperty] private OperationsCardSnapshot _connectors = new();
    [ObservableProperty] private IReadOnlyList<OperationsConversationPreview> _recentConversationSummaries = Array.Empty<OperationsConversationPreview>();
    [ObservableProperty] private IReadOnlyList<OperationsSyncPreview> _recentSyncPasses = Array.Empty<OperationsSyncPreview>();
    [ObservableProperty] private IReadOnlyList<OperationsInboxPreview> _pendingInboxItems = Array.Empty<OperationsInboxPreview>();
    [ObservableProperty] private IReadOnlyList<OperationsImportedDocumentPreview> _recentImportedDocuments = Array.Empty<OperationsImportedDocumentPreview>();
    [ObservableProperty] private IReadOnlyList<OperationsWorkflowRunPreview> _recentWorkflowRuns = Array.Empty<OperationsWorkflowRunPreview>();
    [ObservableProperty] private IReadOnlyList<OperationsConnectorPreview> _connectorPreviews = Array.Empty<OperationsConnectorPreview>();
    public bool HasNextSteps => NextSteps.Count > 0;

    public NavigateHandler? NavigateRequested { get; set; }

    public OperationsViewModel(
        IOperationsActionService operationsActionService,
        IOperationsDrillInService operationsDrillInService,
        IOperationsOverviewService operationsOverviewService,
        ILocalizationService localization,
        ILogger logger)
    {
        _operationsActionService = operationsActionService ?? throw new ArgumentNullException(nameof(operationsActionService));
        _operationsDrillInService = operationsDrillInService ?? throw new ArgumentNullException(nameof(operationsDrillInService));
        _operationsOverviewService = operationsOverviewService ?? throw new ArgumentNullException(nameof(operationsOverviewService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _log = logger?.ForContext<OperationsViewModel>()
               ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        IsLoading = true;
        HasError = false;
        ErrorMessage = string.Empty;

        try
        {
            var snapshot = await _operationsOverviewService.GetSnapshotAsync(ct);
            ApplySnapshot(snapshot);
            HasSnapshot = true;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations page failed to load snapshot");
            HasError = true;
            ErrorMessage = _localization.GetString("Ops_LoadFailed");
            HasSnapshot = false;
            NextSteps = [];
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplySnapshot(OperationsOverviewSnapshot snapshot)
    {
        ConversationIntelligence = snapshot.ConversationIntelligence;
        SyncHealth = snapshot.SyncHealth;
        IngestionBacklog = snapshot.IngestionBacklog;
        WorkflowActivity = snapshot.WorkflowActivity;
        Connectors = snapshot.Connectors;
        RecentConversationSummaries = snapshot.RecentConversationSummaries;
        RecentSyncPasses = snapshot.RecentSyncPasses;
        PendingInboxItems = snapshot.PendingInboxItems;
        RecentImportedDocuments = snapshot.RecentImportedDocuments;
        RecentWorkflowRuns = snapshot.RecentWorkflowRuns;
        ConnectorPreviews = snapshot.ConnectorPreviews;
        NextSteps = NextStepList.From(snapshot, _localization);

        var areas = NameAreasToAttend(snapshot);
        SummaryHeadline = areas.Count > 0
            ? _localization.GetString("Ops_SummaryAttention", areas.Count)
            : _localization.GetString("Ops_SummaryNormal");
        SummaryDetail = string.Join(_localization.GetString("Ops_SummarySeparator"), areas);
    }

    /// <summary>The areas that need attention, by the titles they have on the page.</summary>
    private List<string> NameAreasToAttend(OperationsOverviewSnapshot snapshot)
    {
        var areas = new List<string>();

        if (snapshot.SummariesNeedAttention)
        {
            areas.Add(_localization.GetString("Ops_AreaSummaries/Text"));
        }

        if (snapshot.InboxNeedsAttention)
        {
            areas.Add(_localization.GetString("Ops_AreaInbox/Text"));
        }

        if (snapshot.SyncNeedsAttention)
        {
            areas.Add(_localization.GetString("Ops_AreaSync/Text"));
        }

        if (snapshot.RunToReview is not null)
        {
            areas.Add(_localization.GetString("Ops_AreaWorkflows/Text"));
        }

        return areas;
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    private bool CanEnableConnector(OperationsConnectorPreview? preview) =>
        !IsLoading &&
        !IsEnablingConnector &&
        preview is { PluginId: > 0, CanEnableFromOperations: true };

    private bool CanRetryImportedDocumentIndexing(OperationsImportedDocumentPreview? preview) =>
        !IsLoading &&
        !IsReindexingImportedDocument &&
        preview is { CanRetryIndexingFromOperations: true };

    private Task RefreshConversationSummariesAsync(CancellationToken ct) =>
        RunActionAsync(
            "Refreshing conversation summaries",
            _localization.GetString("Ops_ActionSummariesFailed"),
            token => _operationsActionService.RefreshConversationSummariesAsync(ct: token),
            ct);

    private Task GenerateInboxPreviewsAsync(CancellationToken ct) =>
        RunActionAsync(
            "Generating inbox previews",
            _localization.GetString("Inbox_PreviewsFailed"),
            _operationsActionService.GenerateInboxPreviewsAsync,
            ct);

    [RelayCommand(CanExecute = nameof(CanEnableConnector))]
    private async Task EnableConnectorAsync(OperationsConnectorPreview? preview, CancellationToken ct = default)
    {
        if (preview is null || preview.PluginId <= 0)
        {
            return;
        }

        IsEnablingConnector = true;

        try
        {
            await RunActionAsync(
                "Enabling the connector",
                _localization.GetString("Ops_ActionEnableFailed"),
                token => _operationsActionService.EnableConnectorAsync(preview.PluginId, token),
                ct);
        }
        finally
        {
            IsEnablingConnector = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRetryImportedDocumentIndexing))]
    private async Task RetryImportedDocumentIndexingAsync(OperationsImportedDocumentPreview? preview, CancellationToken ct = default)
    {
        if (preview is null || preview.DocumentId <= 0)
        {
            return;
        }

        IsReindexingImportedDocument = true;

        try
        {
            await RunActionAsync(
                "Re-indexing the document",
                _localization.GetString("Ops_ActionReindexFailed"),
                token => _operationsActionService.ReindexImportedDocumentAsync(preview.DocumentId, token),
                ct);
        }
        finally
        {
            IsReindexingImportedDocument = false;
        }
    }

    private Task RunManualSyncAsync(CancellationToken ct) =>
        RunActionAsync(
            "Sync",
            _localization.GetString("Ops_ActionSyncFailed"),
            _operationsActionService.RunManualSyncAsync,
            ct);

    [RelayCommand]
    private void NavigateToAnalytics() => NavigateRequested?.Invoke("Analytics");

    [RelayCommand]
    private void NavigateToSyncSettings() => NavigateRequested?.Invoke("SyncSettings");

    [RelayCommand]
    private void NavigateToInbox() => NavigateRequested?.Invoke("Inbox");

    [RelayCommand]
    private void NavigateToKnowledgeVault() => NavigateRequested?.Invoke("KnowledgeVault");

    [RelayCommand]
    private void NavigateToWorkflows() => NavigateRequested?.Invoke("Workflows");

    [RelayCommand]
    private void NavigateToPluginManager() => NavigateRequested?.Invoke("PluginManager");

    [RelayCommand]
    private async Task RunNextStepAsync(NextStep? action, CancellationToken ct = default)
    {
        if (action is null)
        {
            return;
        }

        switch (action.Kind)
        {
            case NextStepKind.RefreshConversationSummaries:
                await RefreshConversationSummariesAsync(ct);
                break;

            case NextStepKind.RunManualSync:
                await RunManualSyncAsync(ct);
                break;

            case NextStepKind.GenerateInboxPreviews:
                await GenerateInboxPreviewsAsync(ct);
                break;

            case NextStepKind.RetryImportedDocumentIndexing:
                {
                    var preview = RecentImportedDocuments.FirstOrDefault(item => item.DocumentId == action.TargetId);
                    if (preview is not null && CanRetryImportedDocumentIndexing(preview))
                    {
                        await RetryImportedDocumentIndexingAsync(preview, ct);
                        break;
                    }

                    OpenNextStep(action);

                    break;
                }

            case NextStepKind.EnableConnector:
                {
                    var preview = ConnectorPreviews.FirstOrDefault(item => item.PluginId == action.TargetId);
                    if (preview is not null && CanEnableConnector(preview))
                    {
                        await EnableConnectorAsync(preview, ct);
                        break;
                    }

                    OpenNextStep(action);

                    break;
                }

            case NextStepKind.Navigate:
            default:
                OpenNextStep(action);

                break;
        }
    }

    [RelayCommand]
    private void OpenConversationPreview(OperationsConversationPreview? preview)
    {
        if (preview is null || preview.ConversationId <= 0)
        {
            NavigateRequested?.Invoke("Analytics");
            return;
        }

        _operationsDrillInService.StageConversationRequest(
            new OperationsConversationDrillInRequest(
                preview.ConversationId,
                _localization.GetString("Ops_DrillIn", preview.Title)));
        NavigateRequested?.Invoke("Analytics");
    }

    [RelayCommand]
    private void OpenInboxPreview(OperationsInboxPreview? preview)
    {
        if (preview is null || preview.ItemId <= 0)
        {
            NavigateRequested?.Invoke("Inbox");
            return;
        }

        _operationsDrillInService.StageInboxRequest(
            new OperationsInboxDrillInRequest(
                preview.ItemId,
                _localization.GetString("Ops_DrillIn", preview.Title)));
        NavigateRequested?.Invoke("Inbox");
    }

    [RelayCommand]
    private void OpenImportedDocumentPreview(OperationsImportedDocumentPreview? preview)
    {
        if (preview is null || preview.DocumentId <= 0)
        {
            NavigateRequested?.Invoke("KnowledgeVault");
            return;
        }

        _operationsDrillInService.StageDocumentRequest(
            new OperationsDocumentDrillInRequest(
                preview.DocumentId,
                _localization.GetString("Ops_DrillIn", preview.Title)));
        NavigateRequested?.Invoke("KnowledgeVault");
    }

    [RelayCommand]
    private void OpenWorkflowRunPreview(OperationsWorkflowRunPreview? preview)
    {
        if (preview is null || preview.WorkflowId <= 0 || preview.RunId <= 0)
        {
            NavigateRequested?.Invoke("Workflows");
            return;
        }

        _operationsDrillInService.StageWorkflowRunRequest(
            new OperationsWorkflowRunDrillInRequest(
                preview.WorkflowId,
                preview.RunId,
                _localization.GetString("Ops_DrillIn", preview.Title)));
        NavigateRequested?.Invoke("Workflows");
    }

    [RelayCommand]
    private void OpenSyncPreview(OperationsSyncPreview? preview)
    {
        if (preview is null || preview.SyncLogId <= 0)
        {
            NavigateRequested?.Invoke("SyncSettings");
            return;
        }

        _operationsDrillInService.StageSyncRequest(
            new OperationsSyncDrillInRequest(
                preview.SyncLogId,
                _localization.GetString("Ops_DrillIn", preview.Title)));
        NavigateRequested?.Invoke("SyncSettings");
    }

    [RelayCommand]
    private void OpenConnectorPreview(OperationsConnectorPreview? preview)
    {
        if (preview is null || preview.PluginId <= 0)
        {
            NavigateRequested?.Invoke("PluginManager");
            return;
        }

        _operationsDrillInService.StagePluginRequest(
            new OperationsPluginDrillInRequest(
                preview.PluginId,
                _localization.GetString("Ops_DrillIn", preview.Title)));
        NavigateRequested?.Invoke("PluginManager");
    }

    partial void OnIsLoadingChanged(bool value)
    {
        EnableConnectorCommand.NotifyCanExecuteChanged();
        RetryImportedDocumentIndexingCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsEnablingConnectorChanged(bool value) =>
        EnableConnectorCommand.NotifyCanExecuteChanged();

    partial void OnIsReindexingImportedDocumentChanged(bool value) =>
        RetryImportedDocumentIndexingCommand.NotifyCanExecuteChanged();

    partial void OnConnectorPreviewsChanged(IReadOnlyList<OperationsConnectorPreview> value) =>
        EnableConnectorCommand.NotifyCanExecuteChanged();

    partial void OnRecentImportedDocumentsChanged(IReadOnlyList<OperationsImportedDocumentPreview> value) =>
        RetryImportedDocumentIndexingCommand.NotifyCanExecuteChanged();

    partial void OnNextStepsChanged(IReadOnlyList<NextStep> value) =>
        OnPropertyChanged(nameof(HasNextSteps));

    public void Dispose()
    {
        _log.Debug("OperationsViewModel disposed");
    }

    /// <summary>
    /// Runs one operations action and shows its outcome, then reloads the overview. The awaits
    /// stay on the UI context because the feedback and overview properties are bound. An exception
    /// goes to the log and shows <paramref name="failure"/>, instead of an unobserved command failure.
    /// </summary>
    private async Task RunActionAsync(
        string actionName,
        string failure,
        Func<CancellationToken, Task<OperationsActionResult>> action,
        CancellationToken ct)
    {
        ClearActionFeedback();

        try
        {
            var result = await action(ct);
            ApplyActionFeedback(result);
            await LoadAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Cancelled by the caller; there is no outcome to report.
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Operations action failed: {Action}", actionName);
            ApplyActionFeedback(new OperationsActionResult(false, failure));
        }
    }

    private void ApplyActionFeedback(OperationsActionResult result)
    {
        if (result.IsSuccess)
        {
            HasActionMessage = true;
            ActionMessage = result.Message;
            HasActionError = false;
            ActionErrorMessage = string.Empty;
            return;
        }

        HasActionError = true;
        ActionErrorMessage = result.Message;
        HasActionMessage = false;
        ActionMessage = string.Empty;
    }

    private void ClearActionFeedback()
    {
        HasActionMessage = false;
        ActionMessage = string.Empty;
        HasActionError = false;
        ActionErrorMessage = string.Empty;
    }

    private void OpenNextStep(NextStep action)
    {
        if (string.IsNullOrWhiteSpace(action.Route))
        {
            return;
        }

        _operationsDrillInService.StageTarget(action, _localization.GetString("Ops_DrillIn", action.Title));
        NavigateRequested?.Invoke(action.Route);
    }
}
