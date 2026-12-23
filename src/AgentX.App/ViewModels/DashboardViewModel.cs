using System.Collections.ObjectModel;
using System.Globalization;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.Core.AI;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Search;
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
public partial class DashboardViewModel : ObservableObject, IDisposable
{
    // -- Services ---------------------------------------------
    private readonly IAiService _aiService;
    private readonly IConversationService _conversationService;
    private readonly IDocumentService _documentService;
    private readonly IHardwareDetector _hardwareDetector;
    private readonly ICollectionService _collectionService;
    private readonly IIndexingService _indexingService;
    private readonly IRagPipeline _ragPipeline;
    private readonly IOperationsOverviewService _operationsOverviewService;
    private readonly IOperationsDrillInService _operationsDrillInService;
    private readonly ITemporalIdentityService _temporalIdentity;
    private readonly IStartupGate _startupGate;
    private readonly IPrivacyStatusService _privacyStatusService;
    private readonly ILocalizationService _localization;

    // -- AI Status -------------------------------------------
    // IsOllamaConnected is true while the active provider answers, whichever provider it is. It
    // drives the connection card's status dot.
    [ObservableProperty] private bool _isOllamaConnected;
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
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexedLabel))]
    private int _totalDocuments;

    [ObservableProperty] private int _totalChunks;
    [ObservableProperty] private int _totalCollections;
    [ObservableProperty] private string _totalStorageSize = "0 MB";

    // -- Chat Stats ------------------------------------------
    [ObservableProperty] private int _totalConversations;
    [ObservableProperty] private long _totalTokensUsed;

    // -- System ----------------------------------------------
    [ObservableProperty] private string _gpuName = string.Empty;
    [ObservableProperty] private string _availableRam = string.Empty;
    [ObservableProperty] private bool _hasNpu;
    [ObservableProperty] private string _appVersion = "1.1.0";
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
    public string IndexedLabel => IndexedDocuments is { } indexed
        ? _localization.GetString("Docs_IndexedOf", indexed, TotalDocuments)
        : string.Empty;

    /// <summary>Documents that are in the vault but not searchable: waiting or failed.</summary>
    private int UnindexedDocuments => IndexedDocuments is { } indexed ? Math.Max(0, TotalDocuments - indexed) : 0;

    // -- Quick Actions ---------------------------------------
    [ObservableProperty] private string _quickSearchQuery = string.Empty;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNextSteps))] private IReadOnlyList<NextStep> _nextSteps = Array.Empty<NextStep>();

    // -- Recent Activity -------------------------------------
    [ObservableProperty] private ObservableCollection<DashboardRecentDocumentItem> _recentDocuments = new();
    [ObservableProperty] private ObservableCollection<DashboardRecentConversationItem> _recentConversations = new();

    // -- Visibility Helpers ----------------------------------
    [ObservableProperty] private bool _hasRecentDocuments;
    [ObservableProperty] private bool _hasRecentConversations;
    [ObservableProperty] private bool _hasFileTypeData;
    [ObservableProperty] private bool _hasCollectionData;
    public bool HasNextSteps => NextSteps.Count > 0;

    // -- Knowledge Insights ----------------------------------
    [ObservableProperty] private ObservableCollection<DashboardFileTypeBreakdownItem> _fileTypeBreakdown = new();
    [ObservableProperty] private ObservableCollection<DashboardTopCollectionItem> _topCollections = new();

    // -- Temporal Identity: Belief Conflicts --------------------
    // Empty until the beliefs have been read: "consistent" is claimed only when beliefs exist and
    // none of them conflicts (LoadBeliefConflictsAsync).
    [ObservableProperty] private ObservableCollection<BeliefConflictDisplayItem> _beliefConflicts = new();
    [ObservableProperty] private bool _hasBeliefConflicts;
    [ObservableProperty] private string _beliefConflictsHeadline = string.Empty;
    [ObservableProperty] private string _beliefConflictsStatus = string.Empty;
    [ObservableProperty] private string _beliefConflictsDetail = string.Empty;

    // -- Privacy Posture (AX-QA-008) ----------------------------
    // State-aware replacement for the former unconditional "no cloud, no exceptions" claim. Driven by
    // IPrivacyStatusService over the user's actual settings; the footer shows the strong local-only
    // assurance only when nothing is configured to leave the machine.
    [ObservableProperty] private bool _isFullyPrivate = true;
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
        IRagPipeline ragPipeline,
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
        _ragPipeline = ragPipeline;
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

        var detecting = _localization.GetString("Dash_Detecting");
        GpuName = detecting;
        AvailableRam = detecting;

        ShowFullyLocalPrivacy();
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

    private void ShowFullyLocalPrivacy()
    {
        IsFullyPrivate = true;
        PrivacyTitle = _localization.GetString("Dash_PrivacyLocalTitle");
        PrivacySummary = _localization.GetString("Dash_PrivacyLocalSummary");
    }

    private async Task LoadPrivacyStatusAsync()
    {
        try
        {
            var status = await _privacyStatusService.GetCurrentAsync();

            PrivacyDisclosures.Clear();
            if (status.IsFullyLocal)
            {
                ShowFullyLocalPrivacy();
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
            // Never silently fall back to the strong "100% private" claim on error - that is exactly
            // the false assurance AX-QA-008 is about. Show an honest, neutral state instead.
            Log.Warning(ex, "Failed to evaluate dashboard privacy status");
            IsFullyPrivate = false;
            PrivacyTitle = _localization.GetString("Dash_PrivacyUnavailableTitle");
            PrivacySummary = _localization.GetString("Dash_PrivacyUnavailableSummary");
            PrivacyDisclosures.Clear();
        }
    }

    private async Task LoadAiStatusAsync()
    {
        // The status names the active provider (the built-in model is the default), not Ollama.
        var providerName = ProviderStatusText.GenericName(_localization);
        string? providerId = null;
        var setupRequired = _localization.GetString("Dash_SetupRequired");
        try
        {
            IAiProvider activeProvider;
            try
            {
                activeProvider = _aiService.ActiveProvider;
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("not been initialized", StringComparison.OrdinalIgnoreCase))
            {
                Log.Debug("Dashboard AI status deferred until AI service initialization completes");
                IsOllamaConnected = false;
                ConnectionStatus = _localization.GetString("Dash_AiStarting");
                ActiveModelName = _localization.GetString("Dash_Initializing");
                ProviderAttentionHint = string.Empty;
                return;
            }

            providerId = activeProvider.ProviderId;
            providerName = ProviderStatusText.NameOf(_localization, providerId, activeProvider.DisplayName);

            var connected = await activeProvider.CheckConnectionAsync();
            IsOllamaConnected = connected;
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
            IsOllamaConnected = false;
            ConnectionStatus = ProviderStatusText.NotAvailable(_localization, providerName);
            ActiveModelName = setupRequired;
            ProviderAttentionHint = ProviderStatusText.CheckHint(_localization, providerId, providerName);
        }
    }

    private async Task LoadVaultStatsAsync()
    {
        try
        {
            var docCount = await _documentService.GetTotalDocumentCountAsync();
            TotalDocuments = (int)docCount;

            var storageBytes = await _documentService.GetTotalStorageBytesAsync();
            TotalStorageSize = FormatHelper.FormatBytes(storageBytes);

            var collectionCount = await _collectionService.GetCollectionCountAsync();
            TotalCollections = collectionCount;

            var chunkCount = await _ragPipeline.GetIndexedChunkCountAsync();
            TotalChunks = (int)chunkCount;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load vault stats for dashboard");
            TotalDocuments = 0;
            TotalChunks = 0;
            TotalCollections = 0;
            TotalStorageSize = "0 MB";
        }
    }

    private async Task LoadChatStatsAsync()
    {
        try
        {
            TotalConversations = await _conversationService.GetConversationCountAsync();
            TotalTokensUsed = await _conversationService.GetTotalTokensUsedAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load chat stats for dashboard");
            TotalConversations = 0;
            TotalTokensUsed = 0;
        }
    }

    /// <summary>
    /// The system card, in the user's language. Core formats sizes but words nothing, so the words
    /// around them and the texts for values Windows did not report come from the resources, the
    /// same ones the Hardware Advisor uses where the text is the same.
    /// </summary>
    private async Task LoadSystemInfoAsync()
    {
        try
        {
            var hw = await _hardwareDetector.DetectAsync();
            var ramNotDetected = _localization.GetString("HwAdvisor_RamNotDetected");

            GpuName = IsHardwarePlaceholder(hw.GpuName)
                ? _localization.GetString("HwAdvisor_GpuNotDetected")
                : hw.GpuName.Trim();
            AvailableRam = hw.TotalRamBytes > 0 ? hw.AvailableRamFormatted : ramNotDetected;
            HasNpu = hw.HasNpu;
            TotalRamInfo = hw.TotalRamBytes > 0
                ? _localization.GetString("Dash_TotalRam", hw.TotalRamFormatted)
                : ramNotDetected;
            GpuVramInfo = hw.GpuVramBytes > 0
                ? _localization.GetString("Dash_GpuVram", hw.GpuVramFormatted)
                : _localization.GetString("Dash_IntegratedGpu");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to detect hardware for dashboard");
            var unknown = _localization.GetString("HwAdvisor_Unknown");
            GpuName = _localization.GetString("HwAdvisor_DetectionFailed");
            AvailableRam = unknown;
            HasNpu = false;
            TotalRamInfo = unknown;
            GpuVramInfo = unknown;
        }
    }

    /// <summary>
    /// True for an empty GPU name or one of the placeholders detection reports when a read fails or
    /// is blocked, which the Hardware Advisor also treats as "not detected".
    /// </summary>
    private static bool IsHardwarePlaceholder(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;

        var v = value.Trim();
        return v.Equals("Unknown", StringComparison.OrdinalIgnoreCase)
            || v.Equals("Unknown GPU", StringComparison.OrdinalIgnoreCase)
            || v.Equals("Detection failed", StringComparison.OrdinalIgnoreCase)
            || v.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase);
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
                FileType = d.FileType,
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
                Preview = c.MessageCount == 1
                    ? _localization.GetString("Dash_ConversationMessagesOne")
                    : _localization.GetString("Dash_ConversationMessagesMany", c.MessageCount),
                TimeAgo = FormatHelper.TimeAgoWithMonths(c.UpdatedAt),
                MessageCount = c.MessageCount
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
            // File type distribution
            var distribution = await _documentService.GetFileTypeDistributionAsync();
            var total = distribution.Values.Sum();

            // Color palette for file types
            var colors = new[] { "#AA2024", "#58C4BC", "#41E25E", "#FFB000", "#E6E6E6", "#E0252B", "#B3B3B3", "#7F171A" };
            var colorIndex = 0;

            var breakdown = distribution
                .OrderByDescending(kvp => kvp.Value)
                .Select(kvp => new DashboardFileTypeBreakdownItem
                {
                    FileType = kvp.Key.ToUpperInvariant(),
                    Count = kvp.Value,
                    Percentage = total > 0 ? Math.Round(kvp.Value * 100.0 / total, 1) : 0,
                    Color = colors[colorIndex++ % colors.Length]
                });

            FileTypeBreakdown = new ObservableCollection<DashboardFileTypeBreakdownItem>(breakdown);
            HasFileTypeData = FileTypeBreakdown.Count > 0;

            // Top collections by document count
            var allCollections = await _collectionService.GetAllCollectionsAsync();
            var topCols = allCollections
                .OrderByDescending(c => c.DocumentCount)
                .Take(5)
                .ToList();

            var maxDocCount = topCols.FirstOrDefault()?.DocumentCount ?? 1;
            if (maxDocCount == 0) maxDocCount = 1;

            var topColItems = topCols.Select(c => new DashboardTopCollectionItem
            {
                Name = c.Name,
                DocumentCount = c.DocumentCount,
                BarWidthPercent = c.DocumentCount * 100.0 / maxDocCount,
                CountLabel = _localization.GetString("Dash_CollectionDocs", c.DocumentCount)
            });

            TopCollections = new ObservableCollection<DashboardTopCollectionItem>(topColItems);
            HasCollectionData = TopCollections.Count > 0;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load insights for dashboard");
            FileTypeBreakdown = new ObservableCollection<DashboardFileTypeBreakdownItem>();
            TopCollections = new ObservableCollection<DashboardTopCollectionItem>();
            HasFileTypeData = false;
            HasCollectionData = false;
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
    /// Up to three things to do next, one for each page: the vault first, then what Operations lists.
    /// Setting up AI is not among them: the status at the top of the page already says so and has the
    /// key for it.
    /// </summary>
    private void BuildNextSteps()
    {
        var steps = new List<NextStep>();
        if (VaultStep() is { } vaultStep)
        {
            steps.Add(vaultStep);
        }

        if (Operations is not null)
        {
            steps.AddRange(NextStepList.From(Operations, _localization)
                .Select(step => step with { CommandText = step.OpenText, Kind = NextStepKind.Navigate }));
        }

        NextSteps = steps.DistinctBy(step => step.Route).Take(3).ToList();
    }

    private NextStep? VaultStep()
    {
        var openVault = _localization.GetString("Dash_ActionOpenVault");
        if (IndexedDocuments is not null && TotalDocuments == 0)
        {
            return new NextStep(
                _localization.GetString("Dash_ActionImportTitle"),
                _localization.GetString("Dash_ActionImportDetail"),
                openVault,
                openVault,
                "KnowledgeVault");
        }

        if (UnindexedDocuments <= 0)
        {
            return null;
        }

        var document = Operations?.DocumentToIndex;
        var command = document is null ? openVault : _localization.GetString("Dash_ActionReviewDocument");
        return new NextStep(
            _localization.GetString("Dash_ActionIndexingTitle"),
            _localization.GetString("Dash_ActionIndexingDetail", UnindexedDocuments),
            command,
            command,
            "KnowledgeVault",
            TargetId: document?.DocumentId ?? 0);
    }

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
        Log.Debug("Navigate to Settings (Setup AI) requested from Dashboard");
        NavigateRequested?.Invoke("Settings");
    }

    [RelayCommand]
    private void NavigateToChat()
    {
        Log.Debug("Navigate to Chat requested from Dashboard");
        NavigateRequested?.Invoke("Chat");
    }

    /// <summary>
    /// The New Chat tile starts a conversation the way Ctrl+N and the palette's New Conversation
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
        NavigateRequested?.Invoke(action.Route);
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

    // -- Temporal Identity: Belief Conflicts ------------------------

    /// <summary>
    /// Days back <see cref="ITemporalIdentityService.GetActiveTopicDetailsAsync"/> looks for beliefs when
    /// the card asks whether any were recorded at all.
    /// </summary>
    private const int AllRecordedBeliefsDays = 36_500;

    private async Task LoadBeliefConflictsAsync()
    {
        try
        {
            var conflicts = await _temporalIdentity.GetBeliefConflictsAsync();

            if (conflicts.Any())
            {
                var unknownTopic = _localization.GetString("Dash_UnknownTopic");
                BeliefConflicts = new ObservableCollection<BeliefConflictDisplayItem>(
                    conflicts.Take(5).Select(c => new BeliefConflictDisplayItem
                    {
                        Topic = c.Belief?.Topic ?? unknownTopic,
                        PreviousStance = c.PreviousStance,
                        CurrentStance = c.CurrentStance,
                        ConflictMagnitude = c.ConflictMagnitude,
                        DetectedAt = c.DetectedAt,
                        HasBeenAcknowledged = c.HasBeenAcknowledged,
                        OriginalConflict = c
                    }));
                HasBeliefConflicts = true;
                BeliefConflictsHeadline = conflicts.Count.ToString(CultureInfo.CurrentCulture);
                BeliefConflictsStatus = _localization.GetString("Dash_BeliefEvolvedStatus");
                BeliefConflictsDetail = conflicts.Count == 1
                    ? _localization.GetString("Dash_BeliefEvolvedDetailOne")
                    : _localization.GetString("Dash_BeliefEvolvedDetailMany", conflicts.Count);
                return;
            }

            BeliefConflicts = new ObservableCollection<BeliefConflictDisplayItem>();
            HasBeliefConflicts = false;
            BeliefConflictsHeadline = "0";

            // "Consistent" needs something compared: a view recorded at least twice. With no belief,
            // or only views recorded once, nothing was checked, which the card used to report as
            // "Your beliefs are consistent". The lookup returns the most confident recent topics,
            // so a view seen twice outside them makes the card say too little, never too much.
            var recordedTopics = await _temporalIdentity.GetActiveTopicDetailsAsync(days: AllRecordedBeliefsDays);
            var anyViewComparedOverTime = recordedTopics?.Any(topic => topic.LastRecordedAt > topic.FirstRecordedAt) == true;
            if (!anyViewComparedOverTime)
            {
                BeliefConflictsStatus = _localization.GetString("Dash_BeliefNoneStatus");
                BeliefConflictsDetail = _localization.GetString("Dash_BeliefNoneDetail");
                return;
            }

            BeliefConflictsStatus = _localization.GetString("Dash_BeliefConsistentStatus");
            BeliefConflictsDetail = _localization.GetString("Dash_BeliefConsistentDetail");
        }
        catch (Exception ex)
        {
            // Unknown is not consistent: say the history could not be read.
            Log.Warning(ex, "Failed to load belief conflicts for dashboard");
            BeliefConflicts = new ObservableCollection<BeliefConflictDisplayItem>();
            HasBeliefConflicts = false;
            BeliefConflictsHeadline = string.Empty;
            BeliefConflictsStatus = _localization.GetString("Dash_BeliefUnavailableStatus");
            BeliefConflictsDetail = _localization.GetString("Dash_BeliefUnavailableDetail");
        }
    }

    [RelayCommand]
    private async Task AcknowledgeConflictAsync(BeliefConflictDisplayItem? conflict)
    {
        if (conflict is null) return;

        try
        {
            // Persist the acknowledgement. GetBeliefConflictsAsync filters out acknowledged
            // conflicts at the database level, so without this the dismissed conflict would
            // reappear on the next app launch (KNOWN-ISSUE #8).
            if (conflict.OriginalConflict is not null)
            {
                await _temporalIdentity.AcknowledgeConflictAsync(conflict.OriginalConflict.Id);
                conflict.OriginalConflict.HasBeenAcknowledged = true;
                conflict.OriginalConflict.AcknowledgedAt = DateTime.UtcNow;
            }

            // Remove it from the display
            BeliefConflicts.Remove(conflict);

            if (!BeliefConflicts.Any())
            {
                // Acknowledged is not consistent: the views did change.
                HasBeliefConflicts = false;
                BeliefConflictsHeadline = "0";
                BeliefConflictsStatus = _localization.GetString("Dash_BeliefAcknowledgedStatus");
                BeliefConflictsDetail = _localization.GetString("Dash_BeliefAcknowledgedDetail");
            }

            Log.Information("Acknowledged belief conflict for topic: {Topic}", conflict.Topic);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to acknowledge belief conflict");
        }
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

    public void Dispose()
    {
        Log.Debug("DashboardViewModel disposed");
    }
}

// ===================================================================
//  TEMPORAL IDENTITY DISPLAY ITEMS
// ===================================================================

/// <summary>
/// Display wrapper for BeliefConflictEntity that includes the Topic from the related Belief.
/// </summary>
public class BeliefConflictDisplayItem
{
    public string Topic { get; set; } = string.Empty;
    public string PreviousStance { get; set; } = string.Empty;
    public string CurrentStance { get; set; } = string.Empty;
    public double ConflictMagnitude { get; set; }
    public DateTime DetectedAt { get; set; }
    public bool HasBeenAcknowledged { get; set; }
    public BeliefConflictEntity? OriginalConflict { get; set; }
}

// ===================================================================
//  DISPLAY ITEM CLASSES (top-level for x:Bind DataTemplate support)
// ===================================================================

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
    public string Preview { get; init; } = string.Empty;
    public string TimeAgo { get; init; } = string.Empty;
    public int MessageCount { get; init; }

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Title;
}

/// <summary>
/// Represents a file type with its count and percentage for the distribution chart.
/// </summary>
public class DashboardFileTypeBreakdownItem
{
    public string FileType { get; init; } = string.Empty;
    public int Count { get; init; }
    public double Percentage { get; init; }
    public string Color { get; init; } = "#666666";
    public string PercentageLabel => Figures.Percent(Percentage);
    public string CountLabel => $"({Count})";
}

/// <summary>
/// Represents a top collection for the bar chart on the dashboard.
/// </summary>
public class DashboardTopCollectionItem
{
    public string Name { get; init; } = string.Empty;
    public int DocumentCount { get; init; }
    public double BarWidthPercent { get; init; } // 0-100 relative to largest

    /// <summary>The document count in words, set by the view model in the user's language.</summary>
    public string CountLabel { get; init; } = string.Empty;
}
