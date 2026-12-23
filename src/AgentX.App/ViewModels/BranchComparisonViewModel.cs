using AgentX.App.Helpers;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AgentX.App.ViewModels;

/// <summary>One message in the comparison of two conversations.</summary>
public sealed record ComparedMessage(bool IsUser, string Content)
{
    public bool IsAnswer => !IsUser;

    /// <summary>An answer's text as headings, lists, code and paragraphs.</summary>
    public List<MarkdownSegment> Segments => MarkdownParser.Parse(Content);

    /// <summary>What a screen reader says for this message.</summary>
    public override string ToString() => Content;
}

/// <summary>
/// A branch beside the conversation it came from: the last message both share, and what each
/// says after it. A branch starts as a copy of the messages before it, so the shared part is
/// where the two still read the same.
/// </summary>
public sealed partial class BranchComparisonViewModel : ObservableObject
{
    private readonly IConversationService _conversations;
    private readonly ILocalizationService _localization;
    private readonly long _threadId;
    private readonly long _branchId;

    [ObservableProperty] private string _introduction = string.Empty;
    [ObservableProperty] private string _loadError = string.Empty;
    [ObservableProperty] private string _sharedCount = string.Empty;
    [ObservableProperty] private string _threadCount = string.Empty;
    [ObservableProperty] private string _branchCount = string.Empty;
    [ObservableProperty] private ComparedMessage? _lastShared;
    [ObservableProperty] private bool _isThreadEmpty;
    [ObservableProperty] private bool _isBranchEmpty;
    [ObservableProperty] private IReadOnlyList<ComparedMessage> _threadMessages = [];
    [ObservableProperty] private IReadOnlyList<ComparedMessage> _branchMessages = [];

    public BranchComparisonViewModel(
        IConversationService conversations,
        ILocalizationService localization,
        (long Id, string Title) thread,
        (long Id, string Title) branch)
    {
        _conversations = conversations;
        _localization = localization;
        (_threadId, ThreadTitle) = thread;
        (_branchId, BranchTitle) = branch;
    }

    public string ThreadTitle { get; }

    public string BranchTitle { get; }

    public async Task LoadAsync()
    {
        try
        {
            var thread = Spoken(await _conversations.GetMessagesAsync(_threadId));
            var branch = Spoken(await _conversations.GetMessagesAsync(_branchId));
            var shared = ConversationOverlap.Count(thread, branch);

            LoadError = string.Empty;
            LastShared = shared > 0 ? Shown(thread[shared - 1]) : null;
            SharedCount = shared > 0 ? _localization.GetString("BranchCompare_SharedCount", shared) : string.Empty;
            Introduction = shared > 0
                ? _localization.GetString("BranchCompare_Shared")
                : _localization.GetString("BranchCompare_NothingShared");

            ThreadMessages = thread.Skip(shared).Select(Shown).ToList();
            BranchMessages = branch.Skip(shared).Select(Shown).ToList();
            ThreadCount = CountOf(ThreadMessages);
            BranchCount = CountOf(BranchMessages);
            IsThreadEmpty = ThreadMessages.Count == 0;
            IsBranchEmpty = BranchMessages.Count == 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to compare conversation {ThreadId} with its branch {BranchId}", _threadId, _branchId);
            LoadError = _localization.GetString("BranchCompare_LoadFailed");
        }
    }

    private string CountOf(IReadOnlyList<ComparedMessage> messages) =>
        messages.Count == 0 ? string.Empty : _localization.GetString("BranchCompare_MessageCount", messages.Count);

    private static List<MessageEntity> Spoken(IReadOnlyList<MessageEntity> messages) =>
        messages.Where(message => message.Role is "user" or "assistant").ToList();

    private static ComparedMessage Shown(MessageEntity message) => new(message.Role == "user", message.Content);
}
