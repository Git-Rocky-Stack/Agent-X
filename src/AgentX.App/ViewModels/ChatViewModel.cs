using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using AgentX.App.Helpers;
using AgentX.App.Services;
using AgentX.App.ViewModels.Coordinators;
using AgentX.App.Views;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Helpers;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Audio;
using AgentX.Core.Services.Audio.Models;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Chat.Models;
using AgentX.Core.Services.Feedback;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Privacy;
using AgentX.Core.Services.TemporalIdentity;
using AgentX.Core.Services.TemporalIdentity.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NAudio.Wave;
using Serilog;

namespace AgentX.App.ViewModels;

// ===========================================================================
// CHAT VIEW MODEL - Thin orchestrator that delegates to 4 coordinators.
//
// ConversationCoordinator - CRUD, pinning, folders, search
// MessagingCoordinator - send, stream, stop, feedback, delete messages
// VoiceCoordinator - recording, transcription
// BranchingCoordinator - branch, merge, delete branches
//
// The ViewModel retains UI state (ObservableProperties, Collections) and
// subscribes to coordinator events for synchronization.
// ===========================================================================

public partial class ChatViewModel : ObservableObject, IDisposable
{
    // -- Page State ---------------------------------------------
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _isGenerating;

    /// <summary>The connection status in the user's language, shown beside the header dot.</summary>
    [ObservableProperty] private string _connectionStatus = string.Empty;

    /// <summary>
    /// Where the connection check stands. The header dot takes its tone from this state (by name,
    /// through StatusLamp), never from <see cref="ConnectionStatus"/>, whose words
    /// follow the user's language.
    /// </summary>
    [ObservableProperty] private ChatConnectionState _connectionState = ChatConnectionState.Disconnected;
    [ObservableProperty] private string _userInput = string.Empty;
    [ObservableProperty] private string _currentStreamingResponse = string.Empty;

    // -- Active Conversation ------------------------------------
    [ObservableProperty] private long? _activeConversationId;
    [ObservableProperty] private string _activeConversationTitle = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PromptChoices))]
    private string? _activeSystemPrompt;
    [ObservableProperty] private string? _activeSystemPromptName;

    // -- Panel State --------------------------------------------
    [ObservableProperty] private bool _isConversationPaneOpen = true;
    [ObservableProperty] private bool _isContextInspectorOpen;

    // -- Research Mode ------------------------------------------
    private bool _isResearchMode;
    public bool IsResearchMode
    {
        get => _isResearchMode;
        set
        {
            if (SetProperty(ref _isResearchMode, value))
            {
                OnPropertyChanged(nameof(ResearchModeTooltip));

                // Research Mode decides whether the next message also goes to the web search provider.
                _ = RefreshPrivacyClaimAsync();
            }
        }
    }

    public string ResearchModeTooltip => IsResearchMode
        ? _localization.GetString("Chat_ResearchModeOnTooltip")
        : _localization.GetString("Chat_ResearchModeOffTooltip");

    // -- Orchestration Mode ---------------------------------------
    [ObservableProperty] private ChatOrchestrationMode _orchestrationMode = ChatOrchestrationMode.Standard;

    public int OrchestrationModeIndex
    {
        get => (int)OrchestrationMode;
        set
        {
            var normalizedMode = value switch
            {
                1 => ChatOrchestrationMode.MultiAgentParallel,
                2 => ChatOrchestrationMode.MultiAgentDebate,
                _ => ChatOrchestrationMode.Standard
            };

            if (OrchestrationMode != normalizedMode)
            {
                OrchestrationMode = normalizedMode;
            }
        }
    }

    public string OrchestrationModeTooltip => OrchestrationMode switch
    {
        ChatOrchestrationMode.MultiAgentParallel => _localization.GetString("Chat_OrchestrationParallelTooltip"),
        ChatOrchestrationMode.MultiAgentDebate => _localization.GetString("Chat_OrchestrationDebateTooltip"),
        _ => _localization.GetString("Chat_OrchestrationSoloTooltip")
    };

    // -- Search -------------------------------------------------
    [ObservableProperty] private string _conversationSearchQuery = string.Empty;

    // -- Memory ------------------------------------------------
    // Facts noted from chats (IConversationMemoryService). They are not tied to one conversation:
    // chat adds the ones closest to each new message whichever conversation they came from, so
    // the context inspector lists all of them, with delete and clear all.
    [ObservableProperty] private int _memoryCount;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMemoriesStatus))]
    private string _memoriesStatus = string.Empty;
    public ObservableCollection<ChatMemoryItem> Memories { get; } = new();
    public bool HasMemories => Memories.Count > 0;
    public bool HasMemoriesStatus => !string.IsNullOrEmpty(MemoriesStatus);

    /// <summary>
    /// Asks the operator to confirm deleting every memory. The page supplies it (a dialog); with
    /// none set, nothing is deleted.
    /// </summary>
    public Func<Task<bool>>? ConfirmClearMemoriesAsync { get; set; }

    /// <summary>Asks the user before a branch is merged or deleted. The page shows the dialog.</summary>
    public Func<ConfirmationRequest, Task<bool>>? ConfirmBranchActionAsync { get; set; }

    // --- Privacy claim (empty chat) ---
    // The empty chat claims "100% Private" only while nothing a message sends leaves this
    // computer; otherwise its hint names where messages go instead.
    [ObservableProperty] private bool _isChatPrivate;
    [ObservableProperty] private string _privacyHint = string.Empty;
    private int _privacyClaimVersion;

    // -- Voice Input -------------------------------------------
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private bool _isTranscribing;
    [ObservableProperty] private string _voiceStatusMessage = string.Empty;

    // -- Context Inspector -------------------------------------
    // The texts start empty; the constructor fills them in the user's language (ResetContextInspection).
    [ObservableProperty] private bool _hasContextInspection;
    [ObservableProperty] private string _contextInspectionStatus = string.Empty;
    [ObservableProperty] private string _contextSelectedMessages = "0";
    [ObservableProperty] private string _contextAnchorMessages = "0";
    [ObservableProperty] private string _contextOverflowMessages = "0";
    [ObservableProperty] private string _contextEstimatedPromptTokens = "0";
    [ObservableProperty] private string _contextAssemblyExplanation = string.Empty;
    [ObservableProperty] private string _contextCompressionExplanation = string.Empty;
    [ObservableProperty] private string _contextSummaryPreview = string.Empty;
    [ObservableProperty] private string _contextSummaryFreshness = string.Empty;
    [ObservableProperty] private ObservableCollection<string> _contextSummaryKeyPoints = new();
    [ObservableProperty] private bool _hasContextSummary;
    [ObservableProperty] private bool _isRefreshingConversationSummary;
    [ObservableProperty] private string _conversationSummaryRefreshError = string.Empty;
    [ObservableProperty] private string _contextRecallStatus = string.Empty;
    [ObservableProperty] private ObservableCollection<ChatContextRecallDisplayItem> _contextRecallItems = new();
    [ObservableProperty] private bool _hasContextRecallItems;

    // -- Branching -------------------------------------------------
    [ObservableProperty] private string? _pendingBranchLabel;

    // -- Collections --------------------------------------------
    public ObservableCollection<ChatMessageItem> Messages { get; } = new();
    public ObservableCollection<ConversationListItem> Conversations { get; } = new();
    public ObservableCollection<AiModel> AvailableModels { get; } = new();

    /// <summary>
    /// The model picked in the chat header. Two-way bound to the header ComboBox;
    /// setting it activates that model (see <see cref="OnSelectedModelChanged"/>).
    /// </summary>
    [ObservableProperty] private AiModel? _selectedModel;

    /// <summary>
    /// Activates a model the user picked. The picker also reports the model that is active
    /// already (when the list loads) and nothing at all (while it reloads); neither is a choice.
    /// </summary>
    partial void OnSelectedModelChanged(AiModel? value)
    {
        if (value is not null && !value.IsNamed(_aiService.ActiveModelId))
        {
            _ = ActivateModelAsync(value.Id);
        }
    }

    public ObservableCollection<string> SuggestedQuestions { get; } = new();

    // -- The list of conversations --------------------------------

    /// <summary>How long typing has to pause before the list is searched.</summary>
    internal TimeSpan ConversationSearchDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    private int _conversationListRequest;
    private string? _listedFolder;

    /// <summary>Which folder the list is narrowed to.</summary>
    public FilterPicker<string> FolderFilter { get; }

    /// <summary>There is a folder to narrow the list to.</summary>
    [ObservableProperty] private bool _hasFolders;

    /// <summary>The search or the chosen folder leaves no conversation to list.</summary>
    [ObservableProperty] private bool _hasNoMatchingConversation;

    /// <summary>The list's row of the open conversation; null while the list does not show it.</summary>
    public ConversationListItem? OpenConversationRow =>
        Conversations.FirstOrDefault(conversation => conversation.Id == ActiveConversationId);

    // -- The open conversation's folder ---------------------------

    private IReadOnlyList<string> _folders = ConversationFolders.Offered([]);

    public bool HasOpenConversation => ActiveConversationId is not null;

    /// <summary>The folder the open conversation is in, or null for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderChoices))]
    private string? _openFolder;

    /// <summary>Where the open conversation can go, and where it is.</summary>
    public IReadOnlyList<FolderChoice> FolderChoices =>
    [
        new FolderChoice(null, _localization.GetString("Chat_NoFolder"), OpenFolder is null),
        .. _folders.Select(folder => new FolderChoice(
            folder, ConversationFolders.NameOf(folder, _localization), folder == OpenFolder))
    ];

    // -- The open conversation's system prompt --------------------

    private IReadOnlyList<SystemPromptItem> _systemPrompts = [];

    /// <summary>What the open conversation, or the one about to begin, can follow, and what it does follow.</summary>
    public IReadOnlyList<PromptChoice> PromptChoices =>
    [
        new PromptChoice(null, _localization.GetString("Chat_NoPrompt"), string.IsNullOrEmpty(ActiveSystemPrompt)),
        .. _systemPrompts.Select(prompt => new PromptChoice(
            prompt, prompt.Name, prompt.Content == ActiveSystemPrompt))
    ];

    // -- Branching -----------------------------------------------
    private ConversationBranchTree? _branchTree;
    public ConversationBranchTree? BranchTree
    {
        get => _branchTree;
        set => SetProperty(ref _branchTree, value);
    }

    public bool HasBranches => _branchTree?.TotalBranchCount > 0;

    /// <summary>The main conversation and every branch of it, each branch below the one it was made from.</summary>
    public ObservableCollection<BranchRow> BranchRows { get; } = new();

    /// <summary>The row of the conversation on screen.</summary>
    [ObservableProperty] private BranchRow? _openBranchRow;

    /// <summary>The conversation on screen is a branch, so it can be compared, merged or deleted as one.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompareBranchesCommand))]
    [NotifyCanExecuteChangedFor(nameof(MergeBranchCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteBranchCommand))]
    private bool _isBranchOpen;

    // -- Computed Properties ------------------------------------
    public bool HasNoMessages => Messages.Count == 0;
    public bool CanSend => !string.IsNullOrWhiteSpace(UserInput) && !IsGenerating;
    public bool IsVoiceActive => IsRecording || IsTranscribing;
    /// <summary>
    /// The state of the open conversation's stored summary, in words. Empty while no conversation is open.
    /// </summary>
    public string SummaryStateText
    {
        get
        {
            if (!ActiveConversationId.HasValue)
            {
                return string.Empty;
            }

            return _latestContextInspection?.Summary switch
            {
                null => _localization.GetString("Chat_IntelBadgePending"),
                { IsStale: true } => _localization.GetString("Chat_IntelBadgeStale"),
                _ => _localization.GetString("Chat_IntelBadgeCurrent")
            };
        }
    }

    /// <summary>What there is to say beside that state: a refresh running or failed, or what the summary lacks.</summary>
    public string SummaryDetailText
    {
        get
        {
            if (!ActiveConversationId.HasValue)
            {
                return string.Empty;
            }

            if (IsRefreshingConversationSummary)
            {
                return _localization.GetString("Chat_SummaryRefreshing");
            }

            if (HasConversationSummaryRefreshError)
            {
                return ConversationSummaryRefreshError;
            }

            return _latestContextInspection?.Summary is { IsStale: true, PendingMessageCount: > 0 } summary
                ? _localization.GetString("Chat_SummaryPending", summary.PendingMessageCount)
                : string.Empty;
        }
    }

    public bool SummaryIsCurrent =>
        ActiveConversationId.HasValue && _latestContextInspection?.Summary is { IsStale: false };

    public bool SummaryIsStale =>
        ActiveConversationId.HasValue && _latestContextInspection?.Summary is { IsStale: true };

    /// <summary>A refresh is offered unless the summary already has every message.</summary>
    public bool ShowConversationSummaryRefreshAction => ActiveConversationId.HasValue && !SummaryIsCurrent;

    public bool HasConversationSummaryRefreshError =>
        !string.IsNullOrWhiteSpace(ConversationSummaryRefreshError);
    public string ConversationSummaryRefreshActionText =>
        IsRefreshingConversationSummary
            ? _localization.GetString("Chat_SummaryRefreshingShort")
            : _latestContextInspection?.Summary is null
                ? _localization.GetString("Chat_SummaryCreate")
                : _localization.GetString("Chat_SummaryRefresh");
    public bool CanRefreshConversationSummary =>
        ActiveConversationId.HasValue && !IsRefreshingConversationSummary;

    // -- Coordinators ------------------------------------------
    private readonly IConversationCoordinator _conversationCoordinator;
    private readonly IMessagingCoordinator _messagingCoordinator;
    private readonly IVoiceCoordinator _voiceCoordinator;
    private readonly IBranchingCoordinator _branchingCoordinator;

    // -- Services (retained for model/prompt/connection operations) --
    private readonly IAiService _aiService;
    private readonly IChatService _chatService;
    private readonly IModelManager _modelManager;
    private readonly ISystemPromptService _systemPromptService;
    private readonly IConversationMemoryService _memoryService;
    private readonly INotificationService _notificationService;
    private readonly ITemporalIdentityService _temporalIdentity;
    private readonly IPrivacyStatusService _privacyStatusService;
    private readonly ILocalizationService _localization;

    // -- Streaming assistant message (for token-by-token updates) --
    // The generation streaming into the screen. Null when nothing this view model started is
    // running on the thread on screen. Moving off a thread clears it, so tokens and completions
    // that still arrive for the thread left behind are ignored instead of landing on the one
    // now shown.
    private ChatGeneration? _activeGeneration;

    private ChatContextInspectionSnapshot? _latestContextInspection;

    // The coordinator call of the most recent generation. A generation abandoned by a thread
    // switch can take a moment to wind down; the next one waits for it (briefly) so its last
    // tokens and rows cannot be mistaken for the new generation's.
    private Task? _lastGenerationTask;
    private static readonly TimeSpan PreviousGenerationGrace = TimeSpan.FromSeconds(5);

    // -- Which conversation the screen is on, as a generation sees it --
    // Every move off a thread advances this counter, and a generation carries the value it
    // started under, so work that finishes under a newer value is known to belong to a thread
    // already left (a completion, or messages loaded for a thread the operator moved past).
    private int _conversationEpoch;
    private readonly Dictionary<long, ChatContextInspectionSnapshot> _assistantMessageContextSnapshots = new();
    private bool _disposed;

    // Time the open conversation is on screen, reported to Temporal Identity as engagement when
    // the operator moves off it. The page pauses it while Chat is not the page shown.
    private readonly EngagementTracker _conversationEngagement;
    private bool _isConversationViewShown = true;

    /// <summary>The clock engagement is timed with (a test seam).</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Opens a web page in the default browser (a test seam).</summary>
    internal Action<Uri> OpenExternalLink { get; set; } = static link =>
        Process.Start(new ProcessStartInfo { FileName = link.AbsoluteUri, UseShellExecute = true });

    public ChatViewModel(
        IConversationCoordinator conversationCoordinator,
        IMessagingCoordinator messagingCoordinator,
        IVoiceCoordinator voiceCoordinator,
        IBranchingCoordinator branchingCoordinator,
        IAiService aiService,
        IChatService chatService,
        IModelManager modelManager,
        ISystemPromptService systemPromptService,
        IConversationMemoryService memoryService,
        INotificationService notificationService,
        ITemporalIdentityService temporalIdentity,
        IPrivacyStatusService privacyStatusService,
        ILocalizationService localization)
    {
        _conversationCoordinator = conversationCoordinator;
        _messagingCoordinator = messagingCoordinator;
        _voiceCoordinator = voiceCoordinator;
        _branchingCoordinator = branchingCoordinator;
        _aiService = aiService;
        _chatService = chatService;
        _modelManager = modelManager;
        _systemPromptService = systemPromptService;
        _memoryService = memoryService;
        _notificationService = notificationService;
        _temporalIdentity = temporalIdentity;
        _privacyStatusService = privacyStatusService;
        _localization = localization;

        FolderFilter = new FilterPicker<string>(_localization.GetString("Chat_AllConversations"));
        FolderFilter.PropertyChanged += OnFolderFilterChanged;
        _conversationEngagement = new EngagementTracker(
            temporalIdentity, EngagementTargetType.Conversation, () => UtcNow());

        ActiveConversationTitle = localization.GetString("Chat_NewConversationTitle");
        ShowConnectionState(ChatConnectionState.Disconnected);
        ResetContextInspection();

        SubscribeToCoordinatorEvents();
        Log.Debug("ChatViewModel created with coordinators");
    }

    // ===============================================================
    // COORDINATOR EVENT SUBSCRIPTIONS
    // ===============================================================

    private void SubscribeToCoordinatorEvents()
    {
        // -- MessagingCoordinator ---------------------------------
        _messagingCoordinator.TokenReceived += OnTokenReceived;
        _messagingCoordinator.StreamingCompleted += OnStreamingCompleted;
        _messagingCoordinator.GenerationError += OnGenerationError;
        _messagingCoordinator.NotificationRequested += OnMessagingNotification;

        // -- VoiceCoordinator -------------------------------------
        _voiceCoordinator.RecordingStateChanged += OnRecordingStateChanged;
        _voiceCoordinator.TranscribingStateChanged += OnTranscribingStateChanged;
        _voiceCoordinator.StatusChanged += OnVoiceStatusChanged;
        _voiceCoordinator.NotificationRequested += OnVoiceNotification;

        // -- BranchingCoordinator ---------------------------------
        _branchingCoordinator.NotificationRequested += OnBranchingNotification;
    }

    /// <summary>
    /// The coordinators are app-wide singletons, so a subscription outlives the page that made
    /// it. A view model left subscribed keeps reacting to every other chat's generations.
    /// </summary>
    private void UnsubscribeFromCoordinatorEvents()
    {
        _messagingCoordinator.TokenReceived -= OnTokenReceived;
        _messagingCoordinator.StreamingCompleted -= OnStreamingCompleted;
        _messagingCoordinator.GenerationError -= OnGenerationError;
        _messagingCoordinator.NotificationRequested -= OnMessagingNotification;

        _voiceCoordinator.RecordingStateChanged -= OnRecordingStateChanged;
        _voiceCoordinator.TranscribingStateChanged -= OnTranscribingStateChanged;
        _voiceCoordinator.StatusChanged -= OnVoiceStatusChanged;
        _voiceCoordinator.NotificationRequested -= OnVoiceNotification;

        _branchingCoordinator.NotificationRequested -= OnBranchingNotification;
    }

    private void OnRecordingStateChanged(object? sender, bool isRecording) => IsRecording = isRecording;

    private void OnTranscribingStateChanged(object? sender, bool isTranscribing) => IsTranscribing = isTranscribing;

    private void OnVoiceStatusChanged(object? sender, string message) => VoiceStatusMessage = message;

    private void OnTokenReceived(object? sender, string token)
    {
        if (_activeGeneration is { IsLive: true } generation)
        {
            generation.AssistantMessage.Content += token;
            CurrentStreamingResponse = generation.AssistantMessage.Content;
            OnPropertyChanged(nameof(Messages));
        }
    }

    private void OnStreamingCompleted(object? sender, StreamingCompletedEventArgs e)
    {
        // Only a generation this view model started, still live on the thread it began on, is
        // applied. Anything else was raised for a thread the operator has left, or by another
        // chat sharing the singleton coordinator; adopting it would drag the screen onto that
        // thread and file a sidebar row for it. The stream's output is already persisted, so
        // the thread shows it when it is next opened.
        if (_activeGeneration is not { IsLive: true } generation || generation.Epoch != _conversationEpoch)
        {
            Log.Debug("Discarding a completion this chat is not waiting for");
            return;
        }

        ApplyCompletion(generation, CompletionData.From(e));
    }

    private void OnGenerationError(object? sender, string errorMsg)
    {
        // The send's own result finishes the generation (FinishGeneration); this only shows the
        // error a moment sooner. A failed regeneration keeps the previous answer instead.
        if (_activeGeneration is { IsLive: true, ReplacedAssistantMessage: null } generation)
        {
            generation.AssistantMessage.Content = errorMsg;
            generation.AssistantMessage.IsStreaming = false;
        }
    }

    private void OnMessagingNotification(object? sender, NotificationRequestEventArgs e)
        => ForwardNotification(e);

    private void OnVoiceNotification(object? sender, NotificationRequestEventArgs e)
        => ForwardNotification(e);

    private void OnBranchingNotification(object? sender, NotificationRequestEventArgs e)
        => ForwardNotification(e);

    private void ForwardNotification(NotificationRequestEventArgs e)
    {
        switch (e.Level)
        {
            case "error":
                _notificationService.ShowError(e.Title, e.Message);
                break;
            case "info":
                _notificationService.ShowInfo(e.Title, e.Message);
                break;
            default:
                _notificationService.Show(e.Title, e.Message);
                break;
        }
    }

    // ===============================================================
    // INITIALIZATION
    // ===============================================================

    public async Task InitializeAsync()
    {
        Log.Information("ChatViewModel initializing...");
        try
        {
            // First, and on every visit: a provider changed in Settings must show up here, and
            // this never throws, so a failure further down cannot leave the claim unevaluated.
            await RefreshPrivacyClaimAsync();
            await LoadConversationsAsync();
            await CheckConnectionStatusAsync();
            await LoadAvailableModelsAsync();
            await LoadSystemPromptsAsync();
            await UpdateMemoryCountAsync();
            await RefreshFoldersAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize ChatViewModel");
        }
        Log.Information("ChatViewModel initialized");
    }

    /// <summary>
    /// Lists the conversations that hold what is searched for and are in the chosen folder.
    /// </summary>
    private async Task LoadConversationsAsync()
    {
        var request = ++_conversationListRequest;
        var search = ConversationSearchQuery;
        var folder = _listedFolder = FolderFilter.Selected?.Value;

        var found = await _conversationCoordinator.LoadConversationsAsync(search);
        if (request != _conversationListRequest)
        {
            // Another search or folder was asked for while this one was read
            return;
        }

        if (found is null)
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_ListFailedTitle"),
                _localization.GetString("Chat_ListFailedBody"));
            return;
        }

        Conversations.Clear();
        foreach (var summary in found.Where(summary => folder is null || summary.FolderName == folder))
        {
            Conversations.Add(MapToConversationListItem(summary));
        }

        HasNoMatchingConversation = Conversations.Count == 0 && (folder is not null || !string.IsNullOrWhiteSpace(search));
        OnPropertyChanged(nameof(OpenConversationRow));
    }

    /// <summary>Searches once typing pauses, not at every letter.</summary>
    private async Task SearchConversationsSoonAsync()
    {
        var request = ++_conversationListRequest;
        await Task.Delay(ConversationSearchDelay);
        if (request == _conversationListRequest)
        {
            await LoadConversationsAsync();
        }
    }

    private async Task CheckConnectionStatusAsync()
    {
        try
        {
            var connected = await _aiService.ActiveProvider.CheckConnectionAsync();
            IsConnected = connected;
            ShowConnectionState(connected ? ChatConnectionState.Connected : ChatConnectionState.Disconnected);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to check AI connection status");
            IsConnected = false;
            ShowConnectionState(ChatConnectionState.Disconnected);
        }
    }

    /// <summary>Sets the connection state and its text in the user's language.</summary>
    private void ShowConnectionState(ChatConnectionState state)
    {
        ConnectionState = state;
        ConnectionStatus = state switch
        {
            ChatConnectionState.Checking => _localization.GetString("Chat_ConnectionChecking"),
            ChatConnectionState.Connected => _localization.GetString("Chat_ConnectionConnected"),
            _ => _localization.GetString("Chat_ConnectionDisconnected")
        };
    }

    private async Task LoadAvailableModelsAsync()
    {
        AvailableModels.Clear();
        try
        {
            var models = await _modelManager.GetInstalledModelsAsync();
            // A model for embeddings cannot answer, unless it is what was set to
            foreach (var model in models.Where(model => !model.IsForEmbeddings || model.IsNamed(_aiService.ActiveModelId)))
            {
                AvailableModels.Add(model);
            }

            SelectedModel = AvailableModels.FirstOrDefault(model => model.IsNamed(_aiService.ActiveModelId));
        }
        catch (Exception ex) { Log.Warning(ex, "Failed to load available models"); }
    }

    private async Task LoadSystemPromptsAsync()
    {
        try
        {
            await _systemPromptService.SeedBuiltInPromptsAsync();
            var prompts = await _systemPromptService.GetAllPromptsAsync();
            _systemPrompts = prompts.Select(prompt => new SystemPromptItem(prompt.Id, prompt.Name, prompt.Content)).ToList();
            OnPropertyChanged(nameof(PromptChoices));
        }
        catch (Exception ex) { Log.Warning(ex, "Failed to load system prompts"); }

        // A conversation can be opened before the prompts have names
        ShowSystemPrompt(ActiveSystemPrompt);
    }

    /// <summary>
    /// Shows the instructions the open conversation follows. A conversation stores their text, so
    /// one whose prompt was changed or deleted since has no name to show.
    /// </summary>
    private void ShowSystemPrompt(string? content)
    {
        ActiveSystemPrompt = content;
        ActiveSystemPromptName = string.IsNullOrEmpty(content)
            ? null
            : _systemPrompts.FirstOrDefault(prompt => prompt.Content == content)?.Name
              ?? _localization.GetString("Chat_PromptUnnamed");
    }

    private async Task UpdateMemoryCountAsync()
    {
        try { MemoryCount = await _memoryService.GetMemoryCountAsync(); }
        catch (Exception ex) { Log.Warning(ex, "Failed to update memory count"); }
    }

    /// <summary>Reads the stored memories for the context inspector.</summary>
    private async Task LoadMemoriesAsync()
    {
        try
        {
            var memories = await _memoryService.GetAllMemoriesAsync();
            Memories.Clear();
            foreach (var memory in memories)
            {
                Memories.Add(new ChatMemoryItem { Id = memory.Id, Content = memory.Content });
            }

            MemoryCount = Memories.Count;
            MemoriesStatus = Memories.Count == 0 ? _localization.GetString("Chat_MemoriesEmpty") : string.Empty;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load memories");
            Memories.Clear();
            MemoriesStatus = _localization.GetString("Chat_MemoriesLoadFailed");
        }

        OnPropertyChanged(nameof(HasMemories));
    }

    /// <summary>
    /// Permanently deletes one memory. Chat can note the fact again if later messages state it.
    /// </summary>
    [RelayCommand]
    private async Task DeleteMemoryAsync(ChatMemoryItem? memory)
    {
        if (memory is null) return;

        try
        {
            // False means it was already gone; either way it is no longer stored.
            await _memoryService.DeleteMemoryAsync(memory.Id);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to delete memory {MemoryId}", memory.Id);
            _notificationService.ShowError(
                _localization.GetString("Chat_DeleteMemoryFailedTitle"),
                _localization.GetString("Chat_DeleteMemoryFailedBody"));
            return;
        }

        Memories.Remove(memory);
        MemoryCount = Memories.Count;
        MemoriesStatus = Memories.Count == 0 ? _localization.GetString("Chat_MemoriesEmpty") : string.Empty;
        OnPropertyChanged(nameof(HasMemories));
    }

    /// <summary>Permanently deletes every memory, once the operator confirms.</summary>
    [RelayCommand]
    private async Task ClearMemoriesAsync()
    {
        if (Memories.Count == 0 && MemoryCount == 0) return;
        if (ConfirmClearMemoriesAsync is not { } confirm || !await confirm()) return;

        try
        {
            await _memoryService.DeleteAllMemoriesAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to delete all memories");
            _notificationService.ShowError(
                _localization.GetString("Chat_ClearMemoriesFailedTitle"),
                _localization.GetString("Chat_ClearMemoriesFailedBody"));
            await LoadMemoriesAsync();
            return;
        }

        Memories.Clear();
        MemoryCount = 0;
        MemoriesStatus = _localization.GetString("Chat_MemoriesEmpty");
        OnPropertyChanged(nameof(HasMemories));
    }

    /// <summary>
    /// Works out what the empty chat may say about where messages go, for the provider active now
    /// and the Research Mode switch on screen. The page runs it on every visit, so a provider
    /// changed in Settings is reflected; Refresh connection and the Research Mode switch run it too.
    /// </summary>
    private async Task RefreshPrivacyClaimAsync()
    {
        var version = ++_privacyClaimVersion;
        var (providerId, providerName) = ProviderStatusText.IdentityOf(_aiService);

        IReadOnlyList<PromptRecipient>? recipients;
        try
        {
            recipients = await _privacyStatusService.GetChatMessageRecipientsAsync(providerId, IsResearchMode);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to work out where chat messages are sent");
            recipients = null;
        }

        if (version != _privacyClaimVersion)
        {
            // Research Mode was switched meanwhile; the newer evaluation owns the claim.
            return;
        }

        if (recipients is null)
        {
            // A local claim that could not be confirmed is not made.
            IsChatPrivate = false;
            PrivacyHint = _localization.GetString("Chat_PrivacyUnknown");
            return;
        }

        IsChatPrivate = recipients.Count == 0;
        if (recipients.Count == 0)
        {
            PrivacyHint = providerName is null || providerId == "local"
                ? _localization.GetString("Chat_PrivacyLocalUnnamed")
                : _localization.GetString("Chat_PrivacyLocal", providerName);
            return;
        }

        PrivacyHint = string.Join(" ", recipients.Select(DescribeRecipient));
    }

    private string DescribeRecipient(PromptRecipient recipient)
    {
        var name = recipient.Name ?? string.Empty;
        return recipient.Kind switch
        {
            PromptRecipientKind.CloudAiProvider => _localization.GetString("Chat_PrivacyCloud", name),
            PromptRecipientKind.RemoteOllama => _localization.GetString("Chat_PrivacyRemoteOllama", name),
            PromptRecipientKind.ModelRouting => _localization.GetString("Chat_PrivacyRouting"),
            PromptRecipientKind.SearXng => _localization.GetString("Chat_PrivacySearXng", name),
            _ => _localization.GetString("Chat_PrivacyWebSearch", name),
        };
    }

    /// <summary>Reads which folders are in use, for the list's filter and the open conversation's choices.</summary>
    private async Task RefreshFoldersAsync()
    {
        var inUse = await _conversationCoordinator.LoadFolderNamesAsync();
        _folders = ConversationFolders.Offered(inUse);
        OnPropertyChanged(nameof(FolderChoices));

        FolderFilter.Offer(inUse.Select(folder => new FilterOption<string>(
            folder, ConversationFolders.NameOf(folder, _localization))));
        HasFolders = inUse.Count > 0;
    }

    /// <summary>
    /// Narrows the list to the folder picked. The drop-down lets go of its choice and takes it back
    /// while its entries are replaced; neither is a choice.
    /// </summary>
    private void OnFolderFilterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FolderFilter.Selected)
            && FolderFilter.Selected is { } picked && picked.Value != _listedFolder)
        {
            _ = LoadConversationsAsync();
        }
    }

    private async Task InitializePostSendAsync()
    {
        await LoadSuggestedQuestionsAsync();
        await UpdateMemoryCountAsync();
    }

    private async Task LoadSuggestedQuestionsAsync()
    {
        if (ActiveConversationId is null) return;
        try
        {
            var questions = await _memoryService.GetSuggestedQuestionsAsync(ActiveConversationId.Value);
            SuggestedQuestions.Clear();
            foreach (var q in questions) SuggestedQuestions.Add(q);
        }
        catch (Exception ex) { Log.Warning(ex, "Failed to load suggested questions"); }
    }

    // ===============================================================
    // PROPERTY CHANGE HOOKS
    // ===============================================================

    partial void OnUserInputChanged(string value)
    {
        SendMessageCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanSend));
    }

    partial void OnIsGeneratingChanged(bool value)
    {
        SendMessageCommand.NotifyCanExecuteChanged();
        StopGenerationCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanSend));
    }

    partial void OnIsRecordingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsVoiceActive));
        ToggleVoiceRecordingCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsTranscribingChanged(bool value)
        => OnPropertyChanged(nameof(IsVoiceActive));

    partial void OnActiveConversationIdChanged(long? value)
    {
        OnPropertyChanged(nameof(HasOpenConversation));
        OnPropertyChanged(nameof(OpenConversationRow));
        ConversationSummaryRefreshError = string.Empty;
        NotifySummaryStateChanged();
        NotifyConversationSummaryRefreshStateChanged();

        // Moving off a conversation records the time it was read; the next one starts timing.
        if (_isConversationViewShown)
        {
            _ = value is long conversationId
                ? _conversationEngagement.OpenAsync(conversationId)
                : _conversationEngagement.CloseAsync();
        }
    }

    /// <summary>
    /// The chat page left the screen: the open conversation stops counting as read, and the
    /// time it was shown is recorded.
    /// </summary>
    public Task PauseConversationEngagementAsync()
    {
        _isConversationViewShown = false;
        return _conversationEngagement.CloseAsync();
    }

    /// <summary>The chat page is on screen again: the open conversation counts as read from now.</summary>
    public void ResumeConversationEngagement()
    {
        _isConversationViewShown = true;
        if (ActiveConversationId is long conversationId)
        {
            _ = _conversationEngagement.OpenAsync(conversationId);
        }
    }

    partial void OnIsRefreshingConversationSummaryChanged(bool value)
        => NotifyConversationSummaryRefreshStateChanged();

    // The inspector lists the memories, read afresh each time it opens.
    partial void OnIsContextInspectorOpenChanged(bool value)
    {
        if (value)
        {
            _ = LoadMemoriesAsync();
        }
    }

    partial void OnConversationSummaryRefreshErrorChanged(string value)
        => NotifyConversationSummaryRefreshStateChanged();

    partial void OnOrchestrationModeChanged(ChatOrchestrationMode value)
    {
        OnPropertyChanged(nameof(OrchestrationModeIndex));
        OnPropertyChanged(nameof(OrchestrationModeTooltip));
    }

    partial void OnConversationSearchQueryChanged(string value)
        => _ = SearchConversationsSoonAsync();

    // ===============================================================
    // COMMANDS - Messaging
    // ===============================================================

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendMessageAsync()
    {
        if (string.IsNullOrWhiteSpace(UserInput) || IsGenerating) return;

        var userContent = UserInput.Trim();
        UserInput = string.Empty;

        await SendContentAsync(userContent);
    }

    /// <summary>
    /// Sends <paramref name="userContent"/> as a new prompt in the conversation on screen.
    /// Edit and non-persisted regeneration resend through here rather than through
    /// <see cref="UserInput"/>, so a draft the operator is typing is left alone.
    /// </summary>
    private async Task SendContentAsync(string userContent)
    {
        Log.Debug("Sending message: {MessagePreview}", userContent.Length > 50
            ? userContent[..50] + "..." : userContent);

        // Add user message to UI
        var userMessage = new ChatMessageItem
        {
            Role = "user",
            Content = userContent,
            Timestamp = DateTime.UtcNow,
            IsUser = true,
            IsAssistant = false,
            IsSystem = false,
            IsStreaming = false,
            Localization = _localization
        };
        Messages.Add(userMessage);
        OnPropertyChanged(nameof(HasNoMessages));

        // Create streaming placeholder
        var assistantMessage = CreateStreamingAssistantMessage();
        Messages.Add(assistantMessage);

        var conversationId = ActiveConversationId;
        var systemPrompt = ActiveSystemPrompt;
        var modelId = _aiService.ActiveModelId;
        var isResearchMode = IsResearchMode;
        var orchestrationMode = OrchestrationMode;

        await RunGenerationAsync(
            new ChatGeneration
            {
                Epoch = _conversationEpoch,
                UserMessage = userMessage,
                AssistantMessage = assistantMessage
            },
            () => orchestrationMode == ChatOrchestrationMode.Standard
                ? _messagingCoordinator.SendMessageAsync(
                    userContent, conversationId, systemPrompt, modelId, isResearchMode)
                : _messagingCoordinator.SendMessageAsync(
                    userContent, conversationId, systemPrompt, modelId, isResearchMode, orchestrationMode));
    }

    private ChatMessageItem CreateStreamingAssistantMessage() => new()
    {
        Role = "assistant",
        Content = "",
        Timestamp = DateTime.UtcNow,
        IsUser = false,
        IsAssistant = true,
        IsSystem = false,
        IsStreaming = true,
        Localization = _localization
    };

    /// <summary>
    /// Runs one generation and settles the screen afterwards, whatever the outcome: a
    /// completion, a stop, or a failure all end with generation state cleared, so Send
    /// returns and Stop is not left pointing at nothing. A generation the operator moved
    /// away from is settled by the move itself and changes nothing here when it ends.
    /// </summary>
    private async Task RunGenerationAsync(ChatGeneration generation, Func<Task<SendMessageResult>> start)
    {
        _activeGeneration = generation;
        IsGenerating = true;

        // A generation abandoned by a thread switch may still be winding down. Its remaining
        // events are ignored while this one is not live yet, and waiting for it keeps the rows
        // it may still write out of this generation's view of the conversation.
        var previous = _lastGenerationTask;
        if (previous is { IsCompleted: false })
        {
            await Task.WhenAny(previous, Task.Delay(PreviousGenerationGrace));
        }

        if (!ReferenceEquals(_activeGeneration, generation))
        {
            return;
        }

        generation.IsLive = true;

        SendMessageResult result;
        try
        {
            var coordinatorCall = start();
            _lastGenerationTask = coordinatorCall;
            result = await coordinatorCall;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Chat generation failed unexpectedly");
            result = new SendMessageResult
            {
                ConversationId = ActiveConversationId,
                HadError = true,
                ResponseContent = _localization.GetString("Chat_GenerationError"),
                ErrorMessage = ex.Message
            };
        }

        FinishGeneration(generation, result);
    }

    private void FinishGeneration(ChatGeneration generation, SendMessageResult result)
    {
        if (!ReferenceEquals(_activeGeneration, generation))
        {
            // The operator left this thread (or started over) while it ran. What it produced is
            // persisted and shows when that thread is opened again; its result, including the
            // context inspection the cancel path back-fills, belongs to that thread.
            return;
        }

        _activeGeneration = null;

        if (result.WasCancelled || result.HadError)
        {
            if (generation.ReplacedAssistantMessage is not null)
            {
                // The coordinator kept the previous answer, so the screen shows it again.
                RestoreReplacedAnswer(generation);
            }
            else if (result.WasCancelled)
            {
                generation.AssistantMessage.Content = string.IsNullOrEmpty(result.ResponseContent)
                    ? AppendStopMarker(generation.AssistantMessage.Content)
                    : result.ResponseContent;
            }
            else
            {
                generation.AssistantMessage.Content = result.ResponseContent;
            }

            // The prompt is saved before the answer streams, so it usually outlives a stop or
            // a failure; stamping it lets edit, branch and delete act on the saved row. A send
            // that created its conversation keeps that conversation rather than orphaning it.
            StampPersistedIdentity(generation.UserMessage, result.UserMessageId, result.UserMessageSortOrder, result.ConversationId);
            AdoptConversation(result.ConversationId, result.ConversationTitle);
            UpdateConversationRow();

            if (result.ContextInspection is not null)
            {
                ApplyContextInspection(result.ContextInspection);
            }
        }
        else
        {
            ApplyCompletion(generation, CompletionData.From(result));

            if (generation.ReplacedAssistantMessage is { } replaced)
            {
                if (result.AssistantMessageId is null)
                {
                    // Nothing new was saved (an empty reply), so the previous answer still stands.
                    RestoreReplacedAnswer(generation);
                    _notificationService.ShowInfo(
                        _localization.GetString("Chat_ResponseKeptTitle"),
                        _localization.GetString("Chat_ResponseKeptBody"));
                }
                else if (replaced.MessageId > 0)
                {
                    _assistantMessageContextSnapshots.Remove(replaced.MessageId);
                }
            }
        }

        generation.AssistantMessage.IsStreaming = false;
        IsGenerating = false;
        CurrentStreamingResponse = string.Empty;
    }

    private void ApplyCompletion(ChatGeneration generation, CompletionData completion)
    {
        if (generation.IsCompleted)
        {
            return;
        }

        generation.IsCompleted = true;

        var assistantMessage = generation.AssistantMessage;
        assistantMessage.IsStreaming = false;

        // The final text is authoritative: the offline fallback builds its help text without
        // streaming it, and tokens that raced a stop are only in the final text.
        if (!string.IsNullOrEmpty(completion.ResponseContent) &&
            assistantMessage.Content != completion.ResponseContent)
        {
            assistantMessage.Content = completion.ResponseContent;
        }

        assistantMessage.TokenCount = completion.TokenCount;
        assistantMessage.GenerationTimeMs = completion.GenerationTimeMs;
        StampPersistedIdentity(
            assistantMessage,
            completion.AssistantMessageId,
            completion.AssistantMessageSortOrder,
            completion.ConversationId);
        if (completion.WebCitations is { Count: > 0 } citations)
        {
            assistantMessage.WebCitations = citations;
        }

        ApplyInlineContextNote(assistantMessage, completion.ContextInspection);
        if (completion.AssistantMessageId.HasValue && completion.ContextInspection is not null)
        {
            _assistantMessageContextSnapshots[completion.AssistantMessageId.Value] = completion.ContextInspection;
        }

        // Messages sent in this session carry their persisted identity like loaded ones, so
        // delete, edit, branch and regenerate act on the rows they show.
        StampPersistedIdentity(
            generation.UserMessage,
            completion.UserMessageId,
            completion.UserMessageSortOrder,
            completion.ConversationId);

        AdoptConversation(completion.ConversationId, completion.ConversationTitle);

        UpdateConversationRow();

        // Temporal Identity learns from each prompt once. A regeneration answers a prompt it
        // has already learned from; learning again would count the same message twice.
        if (!generation.IsRegeneration &&
            completion.UserMessageId.HasValue &&
            completion.ConversationId.HasValue)
        {
            LearnFromPromptInBackground(completion.UserMessageId.Value, completion.ConversationId.Value);
        }

        ApplyContextInspection(completion.ContextInspection);

        // Load follow-ups and update memory (non-blocking)
        _ = InitializePostSendAsync();
    }

    /// <summary>
    /// Takes over the conversation a send created when the screen had none yet, and lists it
    /// in the sidebar unless it is already there.
    /// </summary>
    private void AdoptConversation(long? conversationId, string? conversationTitle)
    {
        if (conversationId is not long id || ActiveConversationId == id)
        {
            return;
        }

        ActiveConversationTitle = conversationTitle ?? ActiveConversationTitle;

        // Listed whatever the list is narrowed to, because it is the one on screen, and before it
        // becomes the open one, so the list finds the row to mark as open.
        if (Conversations.All(c => c.Id != id))
        {
            Conversations.Insert(0, new ConversationListItem
            {
                Id = id,
                Title = ActiveConversationTitle,
                UpdatedAt = DateTime.UtcNow,
                IsPinned = false,
                SystemPrompt = ActiveSystemPrompt
            });
        }

        ActiveConversationId = id;
    }

    /// <summary>Brings the open conversation's row up to date: its saved messages, and when it last changed.</summary>
    private void UpdateConversationRow()
    {
        if (OpenConversationRow is { } row)
        {
            row.MessageCount = Messages.Count(message => message.MessageId > 0);
            row.UpdatedAt = DateTime.UtcNow;
        }
    }

    private static void StampPersistedIdentity(
        ChatMessageItem message,
        long? messageId,
        int? sortOrder,
        long? conversationId)
    {
        if (messageId is > 0)
        {
            message.MessageId = messageId.Value;
        }

        if (sortOrder.HasValue)
        {
            message.SortOrder = sortOrder.Value;
        }

        if (conversationId.HasValue)
        {
            message.ConversationId = conversationId.Value;
        }
    }

    private void RestoreReplacedAnswer(ChatGeneration generation)
    {
        var index = Messages.IndexOf(generation.AssistantMessage);
        if (index >= 0 && generation.ReplacedAssistantMessage is not null)
        {
            Messages[index] = generation.ReplacedAssistantMessage;
        }
    }

    private string AppendStopMarker(string content)
    {
        var marker = _localization.GetString("Chat_GenerationStopped");
        return string.IsNullOrEmpty(content) ? marker : content + "\n\n" + marker;
    }

    /// <summary>
    /// Temporal Identity learns from the prompt: the beliefs it states (Past Self and the
    /// dashboard's belief-conflict panel read these), the operator's voice, and insight moments
    /// in the thread. Each step runs even when an earlier one fails. The service keeps nothing in
    /// the shared change tracker, so this can run off the UI thread.
    /// </summary>
    private void LearnFromPromptInBackground(long userMessageId, long conversationId)
    {
        _ = Task.Run(async () =>
        {
            await RunLearningStepAsync(() => _temporalIdentity.ProcessMessageAsync(userMessageId), "belief tracking", userMessageId);
            await RunLearningStepAsync(() => _temporalIdentity.LearnFromMessageAsync(userMessageId), "voice learning", userMessageId);
            await RunLearningStepAsync(() => _temporalIdentity.DetectInsightsAsync(conversationId), "insight detection", userMessageId);
        });
    }

    private static async Task RunLearningStepAsync(Func<Task> step, string stepName, long userMessageId)
    {
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Temporal identity {Step} failed for message {MessageId}", stepName, userMessageId);
        }
    }

    /// <summary>
    /// Moves the screen off whatever generation is running: it is stopped, and anything it
    /// still reports is ignored. Leaves Send usable at once rather than after the stop lands.
    /// </summary>
    private async Task LeaveActiveGenerationAsync()
    {
        var generation = _activeGeneration;
        _activeGeneration = null;
        _conversationEpoch++;

        if (generation is not null || IsGenerating)
        {
            if (generation is not null)
            {
                generation.AssistantMessage.IsStreaming = false;
            }

            await _messagingCoordinator.StopGenerationAsync();
        }

        IsGenerating = false;
        CurrentStreamingResponse = string.Empty;
    }

    private void NotifyGenerationInProgress() =>
        _notificationService.ShowInfo(
            _localization.GetString("Chat_ResponseInProgressTitle"),
            _localization.GetString("Chat_ResponseInProgressBody"));

    [RelayCommand]
    private async Task StopGenerationAsync()
        => await _messagingCoordinator.StopGenerationAsync();

    // ===============================================================
    // COMMANDS - Conversation
    // ===============================================================

    [RelayCommand]
    private async Task NewConversationAsync()
    {
        // A generation belonging to the thread being left must not follow the operator into
        // the blank one: left running, its completion would carry the old thread's id into the
        // null one below and the new conversation would silently become the old one.
        await LeaveActiveGenerationAsync();

        ActiveConversationId = null;
        ActiveConversationTitle = _localization.GetString("Chat_NewConversationTitle");
        OpenFolder = null;
        ShowSystemPrompt(null);
        Messages.Clear();
        SuggestedQuestions.Clear();
        ConversationSummaryRefreshError = string.Empty;
        ResetContextInspection();
        OnPropertyChanged(nameof(HasNoMessages));
        ShowBranchTree(null);
    }

    [RelayCommand]
    private async Task DeleteConversationAsync(long conversationId)
    {
        var isOpen = ActiveConversationId == conversationId;
        if (isOpen && IsGenerating)
        {
            // Nothing may still be writing into the thread being deleted.
            await LeaveActiveGenerationAsync();
        }

        if (!await _conversationCoordinator.DeleteConversationAsync(conversationId))
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_DeleteFailedTitle"),
                _localization.GetString("Chat_DeleteConversationFailedBody"));
            return;
        }

        var item = Conversations.FirstOrDefault(c => c.Id == conversationId);
        if (item is not null)
        {
            Conversations.Remove(item);
        }

        if (isOpen)
        {
            // Time spent in a conversation that no longer exists is not recorded against it.
            _conversationEngagement.Discard();
            await NewConversationAsync();
        }
        else if (ActiveConversationId.HasValue)
        {
            // The open thread may have been a branch of the deleted one, or its parent.
            await RefreshBranchTreeAsync();
        }
    }

    [RelayCommand]
    private async Task SelectConversationAsync(long conversationId)
    {
        if (conversationId <= 0) return;

        // The sidebar is only a cache of the conversation list: a caller arriving before it has
        // loaded (Jump-To on a cold Chat page) or naming a thread it does not show (a filtered
        // list) still opens the conversation it asked for.
        var conversation = Conversations.FirstOrDefault(c => c.Id == conversationId);
        if (conversation is null)
        {
            var summary = await _conversationCoordinator.LoadConversationSummaryAsync(conversationId);
            if (summary is null)
            {
                _notificationService.ShowInfo(
                    _localization.GetString("Chat_ConversationNotFoundTitle"),
                    _localization.GetString("Chat_ConversationNotFoundBody"));
                return;
            }

            conversation = MapToConversationListItem(summary);
        }

        // Picking another thread moves the screen off any running generation just as Ctrl+N
        // does, so it stops that generation and clears the generation state with it.
        await LeaveActiveGenerationAsync();
        var epoch = _conversationEpoch;

        ActiveConversationId = conversationId;
        ActiveConversationTitle = conversation.Title;
        OpenFolder = conversation.FolderName;
        ShowSystemPrompt(conversation.SystemPrompt);
        Messages.Clear();
        ConversationSummaryRefreshError = string.Empty;

        var messageSummaries = await _conversationCoordinator.LoadMessagesAsync(conversationId);
        if (epoch != _conversationEpoch)
        {
            // Another thread was opened while this one loaded.
            return;
        }

        if (messageSummaries is null)
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_OpenFailedTitle"),
                _localization.GetString("Chat_OpenFailedBody"));
        }

        foreach (var ms in messageSummaries ?? [])
        {
            var messageItem = MapToChatMessageItem(ms);
            ReapplyInlineContextNote(messageItem);
            Messages.Add(messageItem);
        }

        OnPropertyChanged(nameof(HasNoMessages));
        LoadContextInspectionForConversation(conversationId);
        await RefreshBranchTreeAsync();
    }

    [RelayCommand]
    private async Task TogglePinAsync(long conversationId)
    {
        if (!await _conversationCoordinator.TogglePinAsync(conversationId))
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_PinFailedTitle"),
                _localization.GetString("Chat_PinFailedBody"));
            return;
        }

        var item = Conversations.FirstOrDefault(c => c.Id == conversationId);
        if (item is null) return;

        item.IsPinned = !item.IsPinned;

        // Keep pinned conversations first, the order the list is loaded in.
        var from = Conversations.IndexOf(item);
        var to = item.IsPinned ? 0 : Conversations.Count(c => c.IsPinned);
        if (from != to)
        {
            Conversations.Move(from, to);
        }
    }

    /// <summary>Moves the open conversation to a folder, or out of the one it is in.</summary>
    [RelayCommand]
    private async Task MoveToFolderAsync(string? folder)
    {
        if (ActiveConversationId is not long conversationId) return;

        folder = string.IsNullOrWhiteSpace(folder) ? null : ConversationFolders.Named(folder, _folders, _localization);
        if (!await _conversationCoordinator.SetConversationFolderAsync(conversationId, folder))
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_FolderFailedTitle"),
                _localization.GetString("Chat_FolderFailedBody"));

            // The key that was pushed took the mark with it
            OnPropertyChanged(nameof(FolderChoices));
            return;
        }

        if (ActiveConversationId == conversationId)
        {
            OpenFolder = folder;
        }

        if (Conversations.FirstOrDefault(c => c.Id == conversationId) is { } row)
        {
            row.FolderName = folder;
        }

        await RefreshFoldersAsync();
        if (FolderFilter.Selected?.Value is { } shown && shown != folder)
        {
            // It is no longer in the folder the list shows
            await LoadConversationsAsync();
        }
    }

    // ===============================================================
    // COMMANDS - Model & Prompt Selection
    // ===============================================================

    /// <summary>
    /// Opens the conversation handed over by whatever navigated here (Jump-To, the
    /// command palette). Without this the chosen conversation is discarded at the page
    /// boundary and Chat opens on whatever thread happened to be active.
    /// </summary>
    public async Task ApplyNavigationParameterAsync(object? parameter)
    {
        // The palette's "New Conversation" and the global Ctrl+N arrive with this
        // intent; without it they would open whatever thread was last active.
        if (parameter is string intent && intent == NavigationIntents.NewConversation)
        {
            await NewConversationAsync();
            return;
        }

        if (parameter is not long conversationId || conversationId <= 0)
        {
            return;
        }

        await SelectConversationAsync(conversationId);
    }

    private async Task ActivateModelAsync(string modelId)
    {
        try
        {
            await _aiService.SetActiveModelAsync(modelId);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to activate the chosen model");
        }
    }

    [RelayCommand]
    private async Task SelectSystemPromptAsync(SystemPromptItem? prompt)
    {
        // The model reads the prompt from the conversation, so an open one has to store it: the
        // choice used to change nothing but the key's label once a conversation had begun.
        if (ActiveConversationId is long conversationId)
        {
            if (!await _conversationCoordinator.SetSystemPromptAsync(conversationId, prompt?.Content))
            {
                _notificationService.ShowError(
                    _localization.GetString("Chat_PromptFailedTitle"),
                    _localization.GetString("Chat_PromptFailedBody"));

                // The key that was pushed took the mark with it
                OnPropertyChanged(nameof(PromptChoices));
                return;
            }

            if (Conversations.FirstOrDefault(c => c.Id == conversationId) is { } row)
            {
                row.SystemPrompt = prompt?.Content;
            }

            if (ActiveConversationId != conversationId) return;
        }

        ShowSystemPrompt(prompt?.Content);
        if (prompt is null) return;

        // A single counter update, awaited here rather than raced against the chat's own
        // queries on the shared context from a background task.
        try { await _systemPromptService.IncrementUsageAsync(prompt.Id); }
        catch (Exception ex) { Log.Warning(ex, "Failed to increment system prompt usage"); }
    }

    // ===============================================================
    // COMMANDS - Per-Message Actions
    // ===============================================================

    [RelayCommand]
    private async Task DeleteMessageAsync(ChatMessageItem? message)
    {
        if (message is null) return;

        if (_activeGeneration is { } generation &&
            (ReferenceEquals(message, generation.UserMessage) || ReferenceEquals(message, generation.AssistantMessage)))
        {
            // Its row is still being written; deleting now would race the save.
            NotifyGenerationInProgress();
            return;
        }

        if (message.MessageId <= 0)
        {
            // Never saved (an offline answer, a stopped or failed response), so the screen is
            // the only place it exists.
            Messages.Remove(message);
            OnPropertyChanged(nameof(HasNoMessages));
            _notificationService.ShowInfo(
                _localization.GetString("Chat_MessageRemovedTitle"),
                _localization.GetString("Chat_MessageRemovedBody"));
            return;
        }

        if (!await _messagingCoordinator.DeleteMessageAsync(message.MessageId))
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_DeleteFailedTitle"),
                _localization.GetString("Chat_DeleteMessageFailedBody"));
            return;
        }

        _assistantMessageContextSnapshots.Remove(message.MessageId);
        Messages.Remove(message);
        UpdateConversationRow();
        OnPropertyChanged(nameof(HasNoMessages));
        _notificationService.ShowInfo(
            _localization.GetString("Chat_MessageDeletedTitle"),
            _localization.GetString("Chat_MessageDeletedBody"));
    }

    [RelayCommand]
    private async Task ThumbsUpAsync(ChatMessageItem? message)
    {
        if (message is null || !message.IsAssistant || message.MessageId <= 0) return;
        var newRating = message.FeedbackRating == "positive" ? "none" : "positive";
        message.FeedbackRating = newRating;
        await _messagingCoordinator.SubmitFeedbackAsync(message.MessageId, ActiveConversationId ?? 0, newRating);
    }

    [RelayCommand]
    private async Task ThumbsDownAsync(ChatMessageItem? message)
    {
        if (message is null || !message.IsAssistant || message.MessageId <= 0) return;
        var newRating = message.FeedbackRating == "negative" ? "none" : "negative";
        message.FeedbackRating = newRating;
        await _messagingCoordinator.SubmitFeedbackAsync(message.MessageId, ActiveConversationId ?? 0, newRating);
    }

    [RelayCommand]
    private async Task RegenerateMessageAsync(ChatMessageItem? message)
    {
        if (message is null || !message.IsAssistant) return;
        if (IsGenerating)
        {
            NotifyGenerationInProgress();
            return;
        }

        var msgIndex = Messages.IndexOf(message);
        if (msgIndex < 1) return;
        var userMessage = Messages[msgIndex - 1];
        if (!userMessage.IsUser) return;

        if (msgIndex != Messages.Count - 1)
        {
            // A new answer can only replace the one that closes the thread: anything after an
            // earlier answer was a reply to it.
            _notificationService.ShowInfo(
                _localization.GetString("Chat_RegenerateLatestOnlyTitle"),
                _localization.GetString("Chat_RegenerateLatestOnlyBody"));
            return;
        }

        if (ActiveConversationId is long conversationId && userMessage.MessageId > 0)
        {
            // The saved prompt is answered again in place: it is not persisted a second time,
            // and the old answer stays (on screen and in the thread) until the new one is saved.
            var replacement = CreateStreamingAssistantMessage();
            Messages[msgIndex] = replacement;

            var promptId = userMessage.MessageId;
            var promptContent = userMessage.Content;
            var systemPrompt = ActiveSystemPrompt;
            var orchestrationMode = OrchestrationMode;

            await RunGenerationAsync(
                new ChatGeneration
                {
                    Epoch = _conversationEpoch,
                    UserMessage = userMessage,
                    AssistantMessage = replacement,
                    ReplacedAssistantMessage = message
                },
                () => _messagingCoordinator.RegenerateResponseAsync(
                    conversationId, promptId, promptContent, systemPrompt, orchestrationMode));
            return;
        }

        // The prompt was never saved (an offline answer, or a send that failed before saving
        // it), so there is no saved exchange to replace: the prompt is simply sent again.
        if (message.MessageId > 0 && !await _messagingCoordinator.DeleteMessageAsync(message.MessageId))
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_RegenerateFailedTitle"),
                _localization.GetString("Chat_RegenerateNotRemovedBody"));
            return;
        }

        Messages.Remove(message);
        Messages.Remove(userMessage);
        OnPropertyChanged(nameof(HasNoMessages));
        await SendContentAsync(userMessage.Content);
    }

    [RelayCommand]
    private void StartEditMessage(ChatMessageItem? message)
    {
        if (message is null || !message.IsUser) return;
        foreach (var msg in Messages.Where(m => m.IsEditing)) msg.IsEditing = false;
        message.EditContent = message.Content;
        message.IsEditing = true;
    }

    [RelayCommand]
    private void CancelEditMessage(ChatMessageItem? message)
    {
        if (message is null) return;
        message.IsEditing = false;
        message.EditContent = string.Empty;
    }

    [RelayCommand]
    private async Task SaveEditMessageAsync(ChatMessageItem? message)
    {
        if (message is null || !message.IsUser || string.IsNullOrWhiteSpace(message.EditContent)) return;
        if (IsGenerating)
        {
            NotifyGenerationInProgress();
            return;
        }

        var msgIndex = Messages.IndexOf(message);
        if (msgIndex < 0) return;
        var newContent = message.EditContent.Trim();

        // Resending persists the new text as a fresh message, so the edited row goes too, with
        // everything after it. The cut starts at the first saved message from the edited one
        // on and is keyed by its persisted id alone: a message never saved has no row to cut
        // from. Nothing is resent unless the cut succeeded.
        var firstSaved = Messages.Skip(msgIndex).FirstOrDefault(m => m.MessageId > 0);
        if (firstSaved is not null && ActiveConversationId is long conversationId &&
            !await _conversationCoordinator.DeleteMessageAndFollowingAsync(conversationId, firstSaved.MessageId))
        {
            _notificationService.ShowError(
                _localization.GetString("Chat_EditNotSentTitle"),
                _localization.GetString("Chat_EditNotSentBody"));
            return;
        }

        message.IsEditing = false;
        while (Messages.Count > msgIndex)
        {
            var removed = Messages[^1];
            if (removed.MessageId > 0)
            {
                _assistantMessageContextSnapshots.Remove(removed.MessageId);
            }

            Messages.RemoveAt(Messages.Count - 1);
        }

        OnPropertyChanged(nameof(HasNoMessages));
        await SendContentAsync(newContent);
    }

    // ===============================================================
    // COMMANDS - Voice
    // ===============================================================

    [RelayCommand]
    private async Task ToggleVoiceRecordingAsync()
    {
        var transcription = await _voiceCoordinator.ToggleRecordingAsync();
        if (!string.IsNullOrWhiteSpace(transcription))
            UserInput = transcription;
    }

    [RelayCommand]
    private async Task PickAudioFileAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.MusicLibrary;
        foreach (var ext in _voiceCoordinator.SupportedFormats) picker.FileTypeFilter.Add(ext);

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var transcription = await _voiceCoordinator.TranscribeFileAsync(file.Path);
        if (!string.IsNullOrWhiteSpace(transcription))
            UserInput = transcription;
    }

    // ===============================================================
    // COMMANDS - Branching
    // ===============================================================

    [RelayCommand]
    private async Task BranchFromMessageAsync(long messageId)
    {
        if (ActiveConversationId is null) return;
        var label = PendingBranchLabel;
        PendingBranchLabel = null;
        if (messageId <= 0)
        {
            _notificationService.ShowInfo(
                _localization.GetString("Chat_CannotBranchTitle"),
                _localization.GetString("Chat_CannotBranchBody"));
            return;
        }

        var result = await _branchingCoordinator.BranchFromMessageAsync(ActiveConversationId.Value, messageId, label);
        if (result is null) return;

        // The branch was made to be continued, so it is what comes on screen
        if (await _conversationCoordinator.LoadConversationSummaryAsync(result.BranchConversationId) is { } summary)
        {
            Conversations.Insert(Conversations.Count(c => c.IsPinned), MapToConversationListItem(summary));
        }

        await SelectConversationAsync(result.BranchConversationId);
    }

    [RelayCommand]
    private async Task SwitchToBranchAsync(long branchConversationId)
    {
        if (branchConversationId != ActiveConversationId)
        {
            await SelectConversationAsync(branchConversationId);
        }
    }

    /// <summary>Adds what the branch on screen says to the end of the main conversation, and opens that.</summary>
    [RelayCommand(CanExecute = nameof(IsBranchOpen))]
    private async Task MergeBranchAsync()
    {
        if (BranchTree is not { } tree || OpenBranch() is not { Node: { } branch }) return;

        var request = new ConfirmationRequest(
            _localization.GetString("Chat_MergeBranchTitle"),
            _localization.GetString("Chat_MergeBranchBody"),
            _localization.GetString("Chat_MergeBranchConfirm"),
            _localization.GetString("Chat_DeleteConversationCancel"));
        if (!await request.IsConfirmedByAsync(ConfirmBranchActionAsync)) return;

        await _branchingCoordinator.MergeToMainAsync(
            new MergeBranchRequest(branch.Conversation.Id, tree.Conversation.Id));
        await SelectConversationAsync(tree.Conversation.Id);
    }

    /// <summary>Deletes the branch on screen and opens the conversation it was made from.</summary>
    [RelayCommand(CanExecute = nameof(IsBranchOpen))]
    private async Task DeleteBranchAsync()
    {
        if (OpenBranch() is not { Node: { } branch, Parent: { } origin }) return;

        var request = new ConfirmationRequest(
            _localization.GetString("Chat_DeleteBranchTitle"),
            _localization.GetString("Chat_DeleteBranchBody", BranchTitle(branch)),
            _localization.GetString("Chat_DeleteConversationConfirm"),
            _localization.GetString("Chat_DeleteConversationCancel"));
        if (!await request.IsConfirmedByAsync(ConfirmBranchActionAsync)) return;

        // Nothing may still be writing into the thread being deleted
        await LeaveActiveGenerationAsync();
        if (!await _branchingCoordinator.DeleteBranchAsync(branch.Conversation.Id)) return;

        // Time spent in a conversation that no longer exists is not recorded against it
        _conversationEngagement.Discard();
        foreach (var id in WithDescendants(branch).Select(node => node.Conversation.Id).ToList())
        {
            if (Conversations.FirstOrDefault(c => c.Id == id) is { } row)
            {
                Conversations.Remove(row);
            }
        }

        await SelectConversationAsync(origin.Conversation.Id);
    }

    /// <summary>Shows the branch on screen beside the conversation it was made from.</summary>
    [RelayCommand(CanExecute = nameof(IsBranchOpen))]
    private void CompareBranches()
    {
        if (OpenBranch() is { Node: { } branch, Parent: { } origin })
        {
            ShowBranchComparison(origin, branch, BranchTitle(origin), BranchTitle(branch));
        }
    }

    /// <summary>The branch on screen and the conversation it was made from; both null on the main one.</summary>
    private (ConversationBranchTree? Node, ConversationBranchTree? Parent) OpenBranch() =>
        BranchTree is { } tree && ActiveConversationId is long open && FindBranchNode(tree, open, parent: null) is { Parent: not null } found
            ? found
            : (null, null);

    /// <summary>Opens the side-by-side comparison window (a test seam).</summary>
    internal Action<ConversationBranchTree, ConversationBranchTree, string, string> ShowBranchComparison { get; set; } =
        static (thread, branch, threadTitle, branchTitle) =>
            new Views.BranchCompareWindow(thread, branch, threadTitle, branchTitle).Activate();

    /// <summary>The node of <paramref name="conversationId"/> in the tree and the thread it branched from.</summary>
    private static (ConversationBranchTree? Node, ConversationBranchTree? Parent) FindBranchNode(
        ConversationBranchTree node, long conversationId, ConversationBranchTree? parent)
    {
        if (node.Conversation?.Id == conversationId)
        {
            return (node, parent);
        }

        foreach (var child in node.Children)
        {
            var found = FindBranchNode(child, conversationId, node);
            if (found.Node is not null)
            {
                return found;
            }
        }

        return (null, null);
    }

    private static IEnumerable<ConversationBranchTree> WithDescendants(ConversationBranchTree node) =>
        node.Children.SelectMany(WithDescendants).Prepend(node);

    /// <summary>The main conversation is called that wherever its branches are listed beside it.</summary>
    private string BranchTitle(ConversationBranchTree node)
    {
        if (ReferenceEquals(node, BranchTree))
        {
            return _localization.GetString("Chat_MainThread");
        }

        return node.Name.Length > 0 ? node.Name : _localization.GetString("Chat_BranchFallbackTitle");
    }

    private async Task RefreshBranchTreeAsync()
    {
        if (ActiveConversationId is not long open) return;

        var tree = await _branchingCoordinator.LoadBranchTreeAsync(open);
        if (ActiveConversationId == open)
        {
            ShowBranchTree(tree);
        }
    }

    private void ShowBranchTree(ConversationBranchTree? tree)
    {
        BranchTree = tree;

        // The list lets go of its lit row while it is refilled, so the row is set again after it
        OpenBranchRow = null;
        BranchRows.Clear();
        if (tree is { Children.Count: > 0 })
        {
            AddBranchRows(tree, parent: null);
        }

        OpenBranchRow = BranchRows.FirstOrDefault(row => row.ConversationId == ActiveConversationId);
        IsBranchOpen = OpenBranch().Node is not null;
        OnPropertyChanged(nameof(HasBranches));
        MarkBranchPoints();
    }

    private void AddBranchRows(ConversationBranchTree node, ConversationBranchTree? parent)
    {
        BranchRows.Add(new BranchRow(
            node.Conversation.Id,
            BranchTitle(node),
            _localization.GetString("BranchCompare_MessageCount", node.Conversation.MessageCount),
            parent is null || ReferenceEquals(parent, BranchTree)
                ? string.Empty
                : _localization.GetString("Chat_BranchOrigin", BranchTitle(parent))));
        foreach (var child in node.Children)
        {
            AddBranchRows(child, node);
        }
    }

    private void MarkBranchPoints()
    {
        foreach (var msg in Messages) { msg.IsBranchPoint = false; msg.BranchCountAtPoint = 0; }
        if (BranchTree is null) return;

        void MarkFromNode(ConversationBranchTree node)
        {
            foreach (var child in node.Children)
            {
                if (child.BranchPointMessageId is not null)
                {
                    var msg = Messages.FirstOrDefault(m => m.MessageId == child.BranchPointMessageId.Value);
                    if (msg is not null) { msg.IsBranchPoint = true; msg.BranchCountAtPoint += 1; }
                }
                MarkFromNode(child);
            }
        }
        MarkFromNode(BranchTree);
    }

    // ===============================================================
    // COMMANDS - UI Helpers
    // ===============================================================

    [RelayCommand]
    private void ToggleConversationPane()
        => IsConversationPaneOpen = !IsConversationPaneOpen;

    [RelayCommand]
    private void ToggleContextInspector()
    {
        if (IsContextInspectorOpen)
        {
            IsContextInspectorOpen = false;
            return;
        }

        if (ActiveConversationId.HasValue)
        {
            LoadContextInspectionForConversation(ActiveConversationId.Value);
        }

        IsContextInspectorOpen = true;
    }

    [RelayCommand]
    private void InspectInlineContext(ChatMessageItem? message)
    {
        if (message is null || !message.IsAssistant || message.MessageId <= 0)
        {
            return;
        }

        if (!_assistantMessageContextSnapshots.TryGetValue(message.MessageId, out var snapshot))
        {
            return;
        }

        ApplyContextInspection(
            snapshot,
            updateLatestContextSnapshot: false,
            selectedAssistantResponse: true);
        IsContextInspectorOpen = true;
    }

    [RelayCommand(CanExecute = nameof(CanRefreshConversationSummary))]
    private async Task RefreshConversationSummaryAsync()
    {
        if (!ActiveConversationId.HasValue)
        {
            return;
        }

        IsRefreshingConversationSummary = true;
        ConversationSummaryRefreshError = string.Empty;

        try
        {
            var result = await _chatService
                .RefreshConversationSummaryInspectionAsync(ActiveConversationId.Value);

            if (result.Succeeded && result.Snapshot is not null)
            {
                ApplyContextInspection(result.Snapshot);
                return;
            }

            ConversationSummaryRefreshError = DescribeSummaryRefreshFailure(result.FailureReason);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to refresh conversation summary for conversation {ConversationId}", ActiveConversationId.Value);
            ConversationSummaryRefreshError = _localization.GetString("Chat_SummaryRefreshFailed");
        }
        finally
        {
            IsRefreshingConversationSummary = false;
        }
    }

    private string DescribeSummaryRefreshFailure(ConversationSummaryRefreshFailure? reason) => reason switch
    {
        ConversationSummaryRefreshFailure.Unavailable => _localization.GetString("Chat_SummaryRefreshUnavailable"),
        ConversationSummaryRefreshFailure.NoSummaryWritten => _localization.GetString("Chat_SummaryRefreshNoUpdate"),
        _ => _localization.GetString("Chat_SummaryRefreshFailed")
    };

    /// <summary>
    /// Opens a web source listed under an answer. Only http and https addresses are links
    /// (<see cref="WebCitationChip.Link"/>), so nothing else a search result carries is launched.
    /// </summary>
    [RelayCommand]
    private void OpenWebCitation(WebCitationChip? chip)
    {
        if (chip?.Link is not { } link)
        {
            return;
        }

        try
        {
            OpenExternalLink(link);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to open web source {Url}", link.AbsoluteUri);
        }
    }

    [RelayCommand]
    private void CopyMessage(string? content)
    {
        if (string.IsNullOrEmpty(content)) return;
        try
        {
            var dataPackage = new Windows.ApplicationModel.DataTransfer.DataPackage();
            dataPackage.SetText(content);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dataPackage);
        }
        catch (Exception ex) { Log.Error(ex, "Failed to copy to clipboard"); }
    }

    [RelayCommand]
    private async Task RefreshConnectionAsync()
    {
        ShowConnectionState(ChatConnectionState.Checking);
        await CheckConnectionStatusAsync();
        await RefreshPrivacyClaimAsync();
        await LoadAvailableModelsAsync();
    }

    [RelayCommand]
    private void UseSuggestedQuestion(string question)
    {
        if (!string.IsNullOrWhiteSpace(question)) { UserInput = question; SuggestedQuestions.Clear(); }
    }

    // ===============================================================
    // MAPPING HELPERS
    // ===============================================================

    private static ConversationListItem MapToConversationListItem(ConversationSummary s) => new()
    {
        Id = s.Id,
        Title = s.Title,
        UpdatedAt = s.UpdatedAt,
        IsPinned = s.IsPinned,
        MessageCount = s.MessageCount,
        FolderName = s.FolderName,
        SystemPrompt = s.SystemPrompt
    };

    private ChatMessageItem MapToChatMessageItem(MessageSummary ms) => new()
    {
        MessageId = ms.MessageId,
        ConversationId = ms.ConversationId,
        SortOrder = ms.SortOrder,
        Role = ms.Role,
        Content = ms.Content,
        Timestamp = ms.Timestamp,
        IsUser = ms.Role == "user",
        IsAssistant = ms.Role == "assistant",
        IsSystem = ms.Role == "system",
        TokenCount = ms.TokenCount,
        GenerationTimeMs = ms.GenerationTimeMs,
        FeedbackRating = ms.FeedbackRating,
        WebCitations = ms.WebCitations.Count > 0 ? ms.WebCitations : null,
        Localization = _localization
    };

    private void ReapplyInlineContextNote(ChatMessageItem message)
    {
        if (!message.IsAssistant || message.MessageId <= 0)
        {
            ClearInlineContextNote(message);
            return;
        }

        if (_assistantMessageContextSnapshots.TryGetValue(message.MessageId, out var snapshot))
        {
            ApplyInlineContextNote(message, snapshot);
            return;
        }

        ClearInlineContextNote(message);
    }

    private static void ApplyInlineContextNote(
        ChatMessageItem message,
        ChatContextInspectionSnapshot? snapshot)
    {
        if (!message.IsAssistant || snapshot is null)
        {
            ClearInlineContextNote(message);
            return;
        }

        message.InlineContextStoryText = snapshot.ContextStoryText;
    }

    private static void ClearInlineContextNote(ChatMessageItem message)
    {
        message.InlineContextStoryText = string.Empty;
    }

    private void LoadContextInspectionForConversation(long conversationId) =>
        ApplyContextInspection(_chatService.GetLatestContextInspection(conversationId));

    private void ApplyContextInspection(
        ChatContextInspectionSnapshot? snapshot,
        bool updateLatestContextSnapshot = true,
        bool selectedAssistantResponse = false)
    {
        if (snapshot is null)
        {
            ResetContextInspection(updateLatestContextSnapshot);
            return;
        }

        if (updateLatestContextSnapshot)
        {
            _latestContextInspection = snapshot;
        }

        HasContextInspection = true;
        ContextInspectionStatus = BuildContextInspectionStatus(snapshot, selectedAssistantResponse);
        ContextSelectedMessages = snapshot.Diagnostics.SelectedMessageCount.ToString();
        ContextAnchorMessages = snapshot.Diagnostics.AnchorMessageCount.ToString();
        ContextOverflowMessages = snapshot.Diagnostics.OverflowMessageCount.ToString();
        ContextEstimatedPromptTokens = snapshot.Diagnostics.EstimatedPromptTokens.ToString();
        ContextAssemblyExplanation = snapshot.AssemblyExplanation;
        ContextCompressionExplanation = snapshot.CompressionExplanation;

        HasContextSummary = snapshot.Summary is not null;
        ContextSummaryPreview = string.IsNullOrWhiteSpace(snapshot.Summary?.PreviewText)
            ? snapshot.Summary?.SummaryText ?? string.Empty
            : snapshot.Summary.PreviewText;
        ContextSummaryFreshness = snapshot.Summary is null
            ? string.Empty
            : _localization.GetString("Chat_SummaryCapturedAt", FormatHelper.TimeAgoWithMonths(snapshot.Summary.GeneratedAt));
        ContextSummaryKeyPoints = new ObservableCollection<string>(snapshot.Summary?.KeyPoints ?? []);

        var assistantRole = _localization.GetString("Chat_RecallRoleAssistant");
        var userRole = _localization.GetString("Chat_RecallRoleUser");
        ContextRecallItems = new ObservableCollection<ChatContextRecallDisplayItem>(
            snapshot.RecallMatches.Select(match => new ChatContextRecallDisplayItem
            {
                ConversationLabel = match.ConversationTitle,
                RoleLabel = match.Role == "assistant" ? assistantRole : userRole,
                PreviewText = match.ContentPreview,
                SimilarityLabel = _localization.GetString("Chat_RecallSimilarity", Math.Round(match.Similarity * 100)),
                TimestampLabel = FormatHelper.TimeAgoWithMonths(match.Timestamp)
            }));
        HasContextRecallItems = ContextRecallItems.Count > 0;
        ContextRecallStatus = HasContextRecallItems
            ? _localization.GetString("Chat_RecallUsed", ContextRecallItems.Count)
            : snapshot.RecallExplanation;
        NotifySummaryStateChanged();
    }

    private void ResetContextInspection(bool updateLatestContextSnapshot = true)
    {
        if (updateLatestContextSnapshot)
        {
            _latestContextInspection = null;
        }

        HasContextInspection = false;
        ContextInspectionStatus = _localization.GetString("Chat_ContextNoneCaptured");
        ContextSelectedMessages = "0";
        ContextAnchorMessages = "0";
        ContextOverflowMessages = "0";
        ContextEstimatedPromptTokens = "0";
        ContextAssemblyExplanation = string.Empty;
        ContextCompressionExplanation = string.Empty;
        ContextSummaryPreview = string.Empty;
        ContextSummaryFreshness = string.Empty;
        ContextSummaryKeyPoints = new ObservableCollection<string>();
        HasContextSummary = false;
        ContextRecallStatus = string.Empty;
        ContextRecallItems = new ObservableCollection<ChatContextRecallDisplayItem>();
        HasContextRecallItems = false;
        NotifySummaryStateChanged();
    }

    private string BuildContextInspectionStatus(
        ChatContextInspectionSnapshot snapshot,
        bool selectedAssistantResponse)
    {
        if (snapshot.HasLimitedVisibility)
        {
            var reason = DescribeLimitedVisibilityReason(snapshot.LimitedVisibilityReason);
            return selectedAssistantResponse
                ? _localization.GetString("Chat_ContextSelectedLimited", reason)
                : _localization.GetString("Chat_ContextLimited", reason);
        }

        return selectedAssistantResponse
            ? _localization.GetString("Chat_ContextSelected")
            : _localization.GetString("Chat_ContextLatest");
    }

    /// <summary>
    /// Why only part of the context could be inspected. The reason arrives as a code; the known
    /// ones are worded in the user's language, any other is shown with its underscores as spaces.
    /// </summary>
    private string DescribeLimitedVisibilityReason(string? reason) => reason switch
    {
        null => _localization.GetString("Chat_LimitedReasonDefault"),
        "multi_agent_orchestration" => _localization.GetString("Chat_LimitedReasonMultiAgent"),
        "no_active_provider" => _localization.GetString("Chat_LimitedReasonNoProvider"),
        "provider_disconnected" => _localization.GetString("Chat_LimitedReasonDisconnected"),
        "summary_only_refresh" => _localization.GetString("Chat_LimitedReasonSummaryOnly"),
        _ => reason.Replace('_', ' ')
    };

    private void NotifySummaryStateChanged()
    {
        OnPropertyChanged(nameof(SummaryStateText));
        OnPropertyChanged(nameof(SummaryDetailText));
        OnPropertyChanged(nameof(SummaryIsCurrent));
        OnPropertyChanged(nameof(SummaryIsStale));
        OnPropertyChanged(nameof(ShowConversationSummaryRefreshAction));
        OnPropertyChanged(nameof(ConversationSummaryRefreshActionText));
        RefreshConversationSummaryCommand.NotifyCanExecuteChanged();
    }

    private void NotifyConversationSummaryRefreshStateChanged()
    {
        OnPropertyChanged(nameof(HasConversationSummaryRefreshError));
        OnPropertyChanged(nameof(ConversationSummaryRefreshActionText));
        OnPropertyChanged(nameof(SummaryDetailText));
        OnPropertyChanged(nameof(ShowConversationSummaryRefreshAction));
        OnPropertyChanged(nameof(CanRefreshConversationSummary));
        RefreshConversationSummaryCommand.NotifyCanExecuteChanged();
    }

    // ===============================================================
    // DISPOSAL
    // ===============================================================

    /// <summary>
    /// Detaches this view model from the singleton coordinators. The coordinators themselves
    /// belong to the DI container and serve the next chat page, so they are not disposed here:
    /// disposing the voice coordinator from a view model left every later chat without voice.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        UnsubscribeFromCoordinatorEvents();
        _activeGeneration = null;

        // The page records the open conversation when it leaves the screen; nothing is written
        // while the view model is being torn down.
        _conversationEngagement.Discard();
        Log.Debug("ChatViewModel disposed");
    }

    /// <summary>
    /// One generation started from this view model: the bubbles it streams into and the
    /// conversation epoch it belongs to.
    /// </summary>
    private sealed class ChatGeneration
    {
        public required int Epoch { get; init; }
        public required ChatMessageItem UserMessage { get; init; }
        public required ChatMessageItem AssistantMessage { get; init; }

        /// <summary>
        /// For a regeneration, the answer being replaced. It stays in the thread until the new
        /// one is saved, and comes back on screen when the new one does not arrive.
        /// </summary>
        public ChatMessageItem? ReplacedAssistantMessage { get; init; }

        public bool IsRegeneration => ReplacedAssistantMessage is not null;

        /// <summary>False while an abandoned earlier generation is still winding down.</summary>
        public bool IsLive { get; set; }

        /// <summary>Whether the completion was applied, from the event or from the result.</summary>
        public bool IsCompleted { get; set; }
    }

    /// <summary>
    /// A completed generation as reported by the coordinator's event or by its result.
    /// </summary>
    private sealed record CompletionData(
        long? ConversationId,
        string? ConversationTitle,
        string ResponseContent,
        int TokenCount,
        double GenerationTimeMs,
        ChatContextInspectionSnapshot? ContextInspection,
        long? AssistantMessageId,
        int? AssistantMessageSortOrder,
        long? UserMessageId,
        int? UserMessageSortOrder,
        IReadOnlyList<WebCitation>? WebCitations)
    {
        public static CompletionData From(StreamingCompletedEventArgs e) => new(
            e.ConversationId,
            e.ConversationTitle,
            e.ResponseContent,
            e.TokenCount,
            e.GenerationTimeMs,
            e.ContextInspection,
            e.AssistantMessageId,
            e.AssistantMessageSortOrder,
            e.UserMessageId,
            e.UserMessageSortOrder,
            e.WebCitations);

        public static CompletionData From(SendMessageResult result) => new(
            result.ConversationId,
            result.ConversationTitle,
            result.ResponseContent,
            result.TokenCount,
            result.GenerationTimeMs,
            result.ContextInspection,
            result.AssistantMessageId,
            result.AssistantMessageSortOrder,
            result.UserMessageId,
            result.UserMessageSortOrder,
            result.WebCitations);
    }
}

public sealed class ChatContextRecallDisplayItem
{
    public string ConversationLabel { get; init; } = string.Empty;
    public string RoleLabel { get; init; } = string.Empty;
    public string PreviewText { get; init; } = string.Empty;
    public string SimilarityLabel { get; init; } = string.Empty;
    public string TimestampLabel { get; init; } = string.Empty;
}

/// <summary>A stored memory as the context inspector lists it.</summary>
public sealed class ChatMemoryItem
{
    public long Id { get; init; }
    public string Content { get; init; } = string.Empty;
}

/// <summary>
/// Where the chat's connection check stands. The member names double as the status words
/// StatusLamp tones by (checking is neutral, connected is GO, disconnected is a fault),
/// so the header dot follows the state, not the translated status text.
/// </summary>
public enum ChatConnectionState
{
    Checking,
    Connected,
    Disconnected
}
