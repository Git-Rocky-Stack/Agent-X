using System.Collections.ObjectModel;
using System.Globalization;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Privacy;
using AgentX.Core.Services.TemporalIdentity;
using AgentX.Core.Services.TemporalIdentity.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>
/// The Dashboard. Every text it builds comes from the localized resources; without a localization
/// service (unit tests), or for a missing resource, the English text is used.
/// </summary>
public partial class DashboardViewModel : ObservableObject
{
    // -- Services ---------------------------------------------
    private readonly IAiService _aiService;
    private readonly IConversationService _conversationService;
    private readonly IDocumentService _documentService;
    private readonly IHardwareDetector _hardwareDetector;
    private readonly ICollectionService _collectionService;
    private readonly IIndexingService _indexingService;
    private readonly IOperationsOverviewService _operationsOverviewService;
    private readonly IOperationsDrillInService _operationsDrillInService;
    private readonly ITemporalIdentityService _temporalIdentity;
    private readonly IStartupGate _startupGate;
    private readonly IPrivacyStatusService _privacyStatusService;
    private readonly ILocalizationService _localization;

    // -- AI Status -------------------------------------------

    /// <summary>Whether the active provider answers, whichever provider it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAiSetup))]
    private bool _isProviderConnected;

    /// <summary>Whether the app is still starting, so that nothing is known about the provider yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAiSetup))]
    private bool _isAiStarting;

    public bool NeedsAiSetup => !IsProviderConnected && !IsAiStarting;

    [ObservableProperty] private string _activeModelName = string.Empty;
    [ObservableProperty] private string _connectionStatus = string.Empty;

    /// <summary>
    /// What to check about the active provider, shown under the connection card only while that
    /// provider cannot be reached. It used to tell everyone to connect Ollama.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProviderAttentionHint))]
    private string _providerAttentionHint = string.Empty;

    public bool HasProviderAttentionHint => !string.IsNullOrEmpty(ProviderAttentionHint);

    // -- Knowledge Vault Stats -------------------------------
    // Null until they have been read: a figure nobody has read is not shown as zero.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DocumentsFigure), nameof(StorageFigure), nameof(CollectionsLabel), nameof(IndexedLabel))]
    private VaultFigures? _vault;

    public string DocumentsFigure => Vault is { } vault ? Figures.Grouped(vault.Documents) : string.Empty;

    public string StorageFigure => Vault is { } vault ? FormatHelper.FormatBytes(vault.StorageBytes) : string.Empty;

    public string CollectionsLabel => Vault is { } vault
        ? _localization.GetString("Dash_Collections", Figures.Grouped(vault.Collections))
        : string.Empty;

    /// <summary>Says so when the documents could not be counted, otherwise empty.</summary>
    [ObservableProperty] private string _vaultProblem = string.Empty;

    // -- Chat Stats ------------------------------------------
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConversationsFigure), nameof(TokensLabel))]
    private ConversationFigures? _conversations;

    public string ConversationsFigure => Conversations is { } chats ? Figures.Grouped(chats.Count) : string.Empty;

    public string TokensLabel => Conversations is { } chats
        ? _localization.GetString("Dash_TokensUsed", Figures.Grouped(chats.Tokens))
        : string.Empty;

    /// <summary>Says so when the conversations could not be counted, otherwise empty.</summary>
    [ObservableProperty] private string _conversationsProblem = string.Empty;

    // -- System ----------------------------------------------
    [ObservableProperty] private string _gpuName = string.Empty;
    [ObservableProperty] private string _totalRamInfo = string.Empty;
    [ObservableProperty] private string _gpuVramInfo = string.Empty;

    // -- Operations Overview -----------------------------------
    /// <summary>
    /// The operations areas as last read, or null before the first read and after a failed one:
    /// the lamps show only what has been observed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOperations))]
    private OperationsOverviewSnapshot? _operations;

    public bool HasOperations => Operations is not null;

    // -- Indexing ---------------------------------------------
    /// <summary>
    /// How many documents can be searched, or null while that is not known: a figure nobody
    /// has read is not shown as "all indexed".
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexedLabel))]
    private int? _indexedDocuments;

    /// <summary>"Indexed: 9 of 12", or empty while the count is not known.</summary>
    public string IndexedLabel => IndexedDocuments is { } indexed && Vault is { } vault
        ? _localization.GetString("Docs_IndexedOf", indexed, vault.Documents)
        : string.Empty;

    // -- Quick Actions ---------------------------------------
    [ObservableProperty] private string _quickSearchQuery = string.Empty;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNextSteps))] private IReadOnlyList<NextStep> _nextSteps = Array.Empty<NextStep>();

    // -- Recent Activity -------------------------------------
    [ObservableProperty] private ObservableCollection<DashboardRecentDocumentItem> _recentDocuments = new();
    [ObservableProperty] private ObservableCollection<DashboardRecentConversationItem> _recentConversations = new();

    // -- Visibility Helpers ----------------------------------
    [ObservableProperty] private bool _hasRecentDocuments;
    [ObservableProperty] private bool _hasRecentConversations;
    public bool HasNextSteps => NextSteps.Count > 0;

    // -- Knowledge Insights ----------------------------------
    [ObservableProperty] private IReadOnlyList<ShareRow> _fileTypes = [];
    [ObservableProperty] private IReadOnlyList<ShareRow> _topCollections = [];

    // -- Views that changed over time ---------------------------
    // Shown only when a recorded view has changed; the page says nothing otherwise.
    [ObservableProperty] private IReadOnlyList<BeliefConflictDisplayItem> _beliefConflicts = [];
    [ObservableProperty] private string _beliefConflictsCount = string.Empty;
    [ObservableProperty] private string _beliefConflictsError = string.Empty;

    // -- What leaves this computer (AX-QA-008) ------------------
    // Read from the user's actual settings. Empty until then: the page promises nothing it has not read.
    [ObservableProperty] private bool _isFullyPrivate;
    [ObservableProperty] private string _privacyTitle = string.Empty;
    [ObservableProperty] private string _privacySummary = string.Empty;
    [ObservableProperty] private ObservableCollection<DashboardPrivacyDisclosureItem> _privacyDisclosures = new();

    // -- Navigation --------------------------------------------
    public NavigateHandler? NavigateRequested { get; set; }

    public DashboardViewModel(
        IAiService aiService,
        IConversationService conversationService,
        IDocumentService documentService,
        IHardwareDetector hardwareDetector,
        ICollectionService collectionService,
        IIndexingService indexingService,
        IOperationsOverviewService operationsOverviewService,
        ITemporalIdentityService temporalIdentity,
        IStartupGate startupGate,
        IPrivacyStatusService privacyStatusService,
        IOperationsDrillInService operationsDrillInService,
        ILocalizationService localization)
    {
        _aiService = aiService;
        _conversationService = conversationService;
        _documentService = documentService;
        _hardwareDetector = hardwareDetector;
        _collectionService = collectionService;
        _indexingService = indexingService;
        _operationsOverviewService = operationsOverviewService;
        _temporalIdentity = temporalIdentity;
        _startupGate = startupGate;
        _privacyStatusService = privacyStatusService;
        _operationsDrillInService = operationsDrillInService;
        _localization = localization;
        ShowPlaceholderTexts();
        Log.Debug("DashboardViewModel created with services");
    }

    /// <summary>What the cards say until their data has been read.</summary>
    private void ShowPlaceholderTexts()
    {
        ActiveModelName = _localization.GetString("Dash_NoModelLoaded");
        ConnectionStatus = _localization.GetString("Dash_CheckingConnection");

        GpuName = _localization.GetString("Dash_Detecting");
    }

    public async Task InitializeAsync()
    {
        Log.Information("Dashboard initializing...");

        // AX-QA-003 follow-up (dashboard race): MainWindow shows this page's shell immediately -
        // before the awaited startup migration completes - so do NOT touch the database until the
        // migration gate has opened. If startup failed and entered the recovery state the gate is
        // cancelled; skip loading entirely (the app is exiting) rather than query a broken schema.
        try
        {
            await _startupGate.WaitForDataReadyAsync();
        }
        catch (OperationCanceledException)
        {
            Log.Warning("Dashboard initialization skipped - startup did not reach a data-ready state");
            return;
        }

        // Run all data-loading tasks in parallel for faster initialization
        await Task.WhenAll(
            LoadAiStatusAsync(),
            LoadVaultStatsAsync(),
            LoadChatStatsAsync(),
            LoadSystemInfoAsync(),
            LoadRecentActivityAsync(),
            LoadInsightsAsync(),
            LoadIndexingStatusAsync(),
            LoadOperationsOverviewAsync(),
            LoadBeliefConflictsAsync(),
            LoadPrivacyStatusAsync());

        BuildNextSteps();

        Log.Information("Dashboard initialized");
    }

    private async Task LoadPrivacyStatusAsync()
    {
        try
        {
            var status = await _privacyStatusService.GetCurrentAsync();

            PrivacyDisclosures.Clear();
            if (status.IsFullyLocal)
            {
                IsFullyPrivate = true;
                PrivacyTitle = _localization.GetString("Dash_PrivacyLocalTitle");
                PrivacySummary = _localization.GetString("Dash_PrivacyLocalSummary");
            }
            else
            {
                IsFullyPrivate = false;
                PrivacyTitle = _localization.GetString("Dash_PrivacyCloudTitle");
                PrivacySummary = _localization.GetString("Dash_PrivacyCloudSummary");
                foreach (var disclosure in status.Disclosures)
                {
                    PrivacyDisclosures.Add(new DashboardPrivacyDisclosureItem
                    {
                        Surface = disclosure.Surface,
                        Detail = disclosure.Detail
                    });
                }
            }
        }
        catch (Exception ex)
        {
            // An error must not read as "no cloud service is switched on" (AX-QA-008).
            Log.Warning(ex, "Failed to evaluate dashboard privacy status");
            IsFullyPrivate = false;
            PrivacyTitle = _localization.GetString("Dash_PrivacyUnavailableTitle");
            PrivacySummary = _localization.GetString("Dash_PrivacyUnavailableSummary");
            PrivacyDisclosures.Clear();
        }
    }

    private async Task LoadAiStatusAsync()
    {
        if (!_aiService.FirstInitialization.IsCompleted)
        {
            IsAiStarting = true;
            IsProviderConnected = false;
            ConnectionStatus = _localization.GetString("Dash_AiStarting");
            ActiveModelName = _localization.GetString("Dash_AiService");
            ProviderAttentionHint = string.Empty;
            _ = LoadAiStatusOnceStartedAsync();
            return;
        }

        IsAiStarting = false;

        // The status names the active provider (the built-in model is the default), not Ollama.
        var providerName = ProviderStatusText.GenericName(_localization);
        string? providerId = null;
        var setupRequired = _localization.GetString("Dash_SetupRequired");
        try
        {
            var activeProvider = _aiService.ActiveProvider;
            providerId = activeProvider.ProviderId;
            providerName = ProviderStatusText.NameOf(_localization, providerId, activeProvider.DisplayName);

            var connected = await activeProvider.CheckConnectionAsync();
            IsProviderConnected = connected;
            ConnectionStatus = connected
                ? ProviderStatusText.Connected(_localization, providerName)
                : ProviderStatusText.NotAvailable(_localization, providerName);
            ActiveModelName = connected && !string.IsNullOrEmpty(_aiService.ActiveModelId)
                ? _aiService.ActiveModelId
                : setupRequired;

            // Only a provider that cannot be reached needs attention, and the advice is for it.
            ProviderAttentionHint = connected
                ? string.Empty
                : ProviderStatusText.CheckHint(_localization, providerId, providerName);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to check AI connection status for dashboard");
            IsProviderConnected = false;
            ConnectionStatus = ProviderStatusText.NotAvailable(_localization, providerName);
            ActiveModelName = setupRequired;
            ProviderAttentionHint = ProviderStatusText.CheckHint(_localization, providerId, providerName);
        }
    }

    /// <summary>The page is often open before the AI service is: read the status again then.</summary>
    private async Task LoadAiStatusOnceStartedAsync()
    {
        await _aiService.FirstInitialization;
        await LoadAiStatusAsync();
    }

    private async Task LoadVaultStatsAsync()
    {
        try
        {
            Vault = new VaultFigures(
                await _documentService.GetTotalDocumentCountAsync(),
                await _documentService.GetTotalStorageBytesAsync(),
                await _collectionService.GetCollectionCountAsync());
            VaultProblem = string.Empty;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load vault stats for dashboard");
            Vault = null;
            VaultProblem = _localization.GetString("Ops_NotRead");
        }
    }

    private async Task LoadChatStatsAsync()
    {
        try
        {
            Conversations = new ConversationFigures(
                await _conversationService.GetConversationCountAsync(),
                await _conversationService.GetTotalTokensUsedAsync());
            ConversationsProblem = string.Empty;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load chat stats for dashboard");
            Conversations = null;
            ConversationsProblem = _localization.GetString("Ops_NotRead");
        }
    }

    /// <summary>
    /// The system card. A figure Windows did not report is left out; only the graphics adapter,
    /// which heads the card, is said to be missing.
    /// </summary>
    private async Task LoadSystemInfoAsync()
    {
        try
        {
            var hardware = await _hardwareDetector.DetectAsync();

            GpuName = hardware.IsGpuKnown
                ? hardware.GpuName
                : _localization.GetString("HwAdvisor_GpuNotDetected");
            TotalRamInfo = hardware.TotalRamBytes > 0
                ? _localization.GetString("Dash_TotalRam", hardware.TotalRamFormatted)
                : string.Empty;
            GpuVramInfo = hardware.GpuVramBytes > 0
                ? _localization.GetString("Dash_GpuVram", hardware.GpuVramFormatted)
                : hardware.IsGpuKnown ? _localization.GetString("Dash_IntegratedGpu") : string.Empty;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to detect hardware for dashboard");
            GpuName = _localization.GetString("HwAdvisor_DetectionFailed");
            TotalRamInfo = string.Empty;
            GpuVramInfo = string.Empty;
        }
    }

    private async Task LoadRecentActivityAsync()
    {
        try
        {
            var docs = await _documentService.GetRecentDocumentsAsync(5);
            var recentDocs = docs.Take(5).Select(d => new DashboardRecentDocumentItem
            {
                Id = d.Id,
                FileName = d.FileName,
                FileType = FileTypeHelper.GetLabel(d.FileType),
                ImportedAgo = FormatHelper.TimeAgoWithMonths(d.ImportedAt),
                FileSize = FormatHelper.FormatBytes(d.FileSizeBytes)
            });

            RecentDocuments = new ObservableCollection<DashboardRecentDocumentItem>(recentDocs);
            HasRecentDocuments = RecentDocuments.Count > 0;

            var untitled = _localization.GetString("Dash_UntitledConversation");
            var conversations = await _conversationService.GetRecentConversationsAsync(5);
            var recentConvos = conversations.Take(5).Select(c => new DashboardRecentConversationItem
            {
                Id = c.Id,
                Title = string.IsNullOrWhiteSpace(c.Title) ? untitled : c.Title,
                Detail = _localization.GetString("Dash_ConversationMessages", c.MessageCount),
                TimeAgo = FormatHelper.TimeAgoWithMonths(c.UpdatedAt)
            });

            RecentConversations = new ObservableCollection<DashboardRecentConversationItem>(recentConvos);
            HasRecentConversations = RecentConversations.Count > 0;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load recent activity for dashboard");
            RecentDocuments = new ObservableCollection<DashboardRecentDocumentItem>();
            RecentConversations = new ObservableCollection<DashboardRecentConversationItem>();
            HasRecentDocuments = false;
            HasRecentConversations = false;
        }
    }

    private async Task LoadInsightsAsync()
    {
        try
        {
            var distribution = await _documentService.GetFileTypeDistributionAsync();
            var total = distribution.Values.Sum();
            var otherName = _localization.GetString("Ana_OtherShares");
            string Describe(Share share) => _localization.GetString("Dash_CollectionDocs", share.Count);

            FileTypes = ShareRow.List(
                distribution.OrderByDescending(type => type.Value)
                    .Select(type => new Share(FileTypeHelper.GetLabel(type.Key), type.Value)).ToList(),
                total, otherName, Describe);

            // The largest five; a document can be in several collections, so the rest is not added up.
            var collections = await _collectionService.GetAllCollectionsAsync();
            TopCollections = ShareRow.List(
                collections.Where(collection => collection.DocumentCount > 0)
                    .OrderByDescending(collection => collection.DocumentCount).Take(5)
                    .Select(collection => new Share(collection.Name, collection.DocumentCount)).ToList(),
                total, otherName, Describe);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the document types and collections for the dashboard");
            FileTypes = [];
            TopCollections = [];
        }
    }

    private async Task LoadIndexingStatusAsync()
    {
        try
        {
            IndexedDocuments = await _indexingService.GetIndexedDocumentCountAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load indexing status for dashboard");
            IndexedDocuments = null;
        }
    }

    private async Task LoadOperationsOverviewAsync()
    {
        try
        {
            Operations = await _operationsOverviewService.GetSnapshotAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load dashboard operations overview");
            Operations = null;
        }
    }

    /// <summary>
    /// Up to three things to do next, one for each page, from the list Operations reads too.
    /// Setting up AI is not among them: the status at the top of the page already says so and has the
    /// key for it.
    /// </summary>
    private void BuildNextSteps() =>
        NextSteps = Operations is null
            ? []
            : NextStepList.WaitingAndOffers(Operations, _localization)
                .DistinctBy(step => step.Route)
                .Take(3)
                .Select(step => step with { CommandText = step.OpenText, Kind = NextStepKind.Navigate })
                .ToList();

    // -- Commands ---------------------------------------------

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Log.Debug("Dashboard refresh requested");
        await InitializeAsync();
    }

    [RelayCommand]
    private void SetupAi()
    {
        Log.Debug("Navigate to Settings (Set Up AI) requested from Dashboard");
        NavigateRequested?.Invoke("Settings");
    }

    [RelayCommand]
    private void NavigateToChat()
    {
        Log.Debug("Navigate to Chat requested from Dashboard");
        NavigateRequested?.Invoke("Chat");
    }

    /// <summary>
    /// The New Conversation key starts a conversation the way Ctrl+N and the palette's New Conversation
    /// do. A plain navigation reopened whatever thread the cached Chat page had open.
    /// </summary>
    [RelayCommand]
    private void StartNewChat()
    {
        Log.Debug("New chat requested from Dashboard");
        NavigateRequested?.Invoke("Chat", NavigationIntents.NewConversation);
    }

    [RelayCommand]
    private void NavigateToVault()
    {
        Log.Debug("Navigate to Knowledge Vault requested from Dashboard");
        NavigateRequested?.Invoke("KnowledgeVault");
    }

    [RelayCommand]
    private void NavigateToOperations()
    {
        Log.Debug("Navigate to Operations requested from Dashboard");
        NavigateRequested?.Invoke("Operations");
    }

    [RelayCommand]
    private void OpenNextStep(NextStep? action)
    {
        if (action is null || string.IsNullOrWhiteSpace(action.Route))
        {
            return;
        }

        _operationsDrillInService.StageTarget(action, _localization.GetString("Dash_DrillInSourceLabel", action.Title));
        Log.Debug("Navigate to {Route} requested from Dashboard recommended actions", action.Route);
        NavigateRequested?.Invoke(action.Route, action.Intent);
    }

    /// <summary>
    /// Hands the dashboard search box's query to the Search page. The query travels as the
    /// navigation payload so the user lands on results rather than an empty search box.
    /// </summary>
    [RelayCommand]
    private void QuickSearch()
    {
        var query = QuickSearchQuery?.Trim();
        if (string.IsNullOrEmpty(query))
        {
            return;
        }

        Log.Debug("Quick search: {Query}", query);
        NavigateRequested?.Invoke("Search", query);
    }

    // -- Views that changed over time -------------------------------

    private async Task LoadBeliefConflictsAsync()
    {
        try
        {
            var conflicts = await _temporalIdentity.GetBeliefConflictsAsync();
            BeliefConflicts = conflicts.Take(5)
                .Select(conflict => new BeliefConflictDisplayItem(
                    conflict.Id,
                    conflict.Belief?.Topic ?? _localization.GetString("Dash_UnknownTopic"),
                    conflict.PreviousStance,
                    conflict.CurrentStance))
                .ToList();
            BeliefConflictsCount = _localization.GetString("Dash_BeliefTopicsChanged", conflicts.Count);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load belief conflicts for dashboard");
            BeliefConflicts = [];
        }
    }

    /// <summary>Hides a changed view for good and shows the next one.</summary>
    [RelayCommand]
    private async Task AcknowledgeConflictAsync(BeliefConflictDisplayItem? conflict)
    {
        if (conflict is null) return;

        try
        {
            await _temporalIdentity.AcknowledgeConflictAsync(conflict.Id);
            BeliefConflictsError = string.Empty;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to acknowledge belief conflict {Id}", conflict.Id);
            BeliefConflictsError = _localization.GetString("Dash_BeliefAcknowledgeFailed");
            return;
        }

        await LoadBeliefConflictsAsync();
    }

    /// <summary>Opens the vault on the document of a recent row.</summary>
    [RelayCommand]
    private void OpenRecentDocument(DashboardRecentDocumentItem? document)
    {
        if (document is not null)
        {
            NavigateRequested?.Invoke("KnowledgeVault", document.Id);
        }
    }

    /// <summary>Opens the chat on the conversation of a recent row.</summary>
    [RelayCommand]
    private void OpenRecentConversation(DashboardRecentConversationItem? conversation)
    {
        if (conversation is not null)
        {
            NavigateRequested?.Invoke("Chat", conversation.Id);
        }
    }

    [RelayCommand]
    private void NavigateToPastSelf()
    {
        Log.Debug("Navigate to Past Self requested from Dashboard");
        NavigateRequested?.Invoke("PastSelf");
    }

}

/// <summary>What the Knowledge Vault holds.</summary>
public sealed record VaultFigures(long Documents, long StorageBytes, int Collections);

/// <summary>How many conversations there are, and the tokens in them.</summary>
public sealed record ConversationFigures(int Count, long Tokens);

// -- Temporal identity display items --

/// <summary>A view that changed: the topic, what was said first and what is said now.</summary>
public sealed record BeliefConflictDisplayItem(long Id, string Topic, string PreviousStance, string CurrentStance)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Topic;
}

// -- Display item classes --

/// <summary>
/// A single privacy disclosure (a feature that sends data off the machine) for display in the
/// dashboard's state-aware privacy footer (AX-QA-008).
/// </summary>
public class DashboardPrivacyDisclosureItem
{
    public string Surface { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
}

/// <summary>
/// Represents a recently imported document for display on the dashboard.
/// </summary>
public class DashboardRecentDocumentItem
{
    public long Id { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string FileType { get; init; } = string.Empty;
    public string ImportedAgo { get; init; } = string.Empty;
    public string FileSize { get; init; } = string.Empty;

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => FileName;
}

/// <summary>
/// Represents a recent AI conversation for display on the dashboard.
/// </summary>
public class DashboardRecentConversationItem
{
    public long Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string TimeAgo { get; init; } = string.Empty;

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Title;
}
