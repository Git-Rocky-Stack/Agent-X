using AgentX.Core.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AgentX.App.ViewModels;

/// <summary>
/// Represents a conversation entry in the sidebar list.
/// </summary>
public class ConversationListItem : ObservableObject
{
    private bool _isPinned;
    private string _lastMessage = string.Empty;
    private string? _folderName;
    private DateTime _updatedAt;
    private int _messageCount;

    public long Id { get; set; }
    public string Title { get; set; } = string.Empty;

    /// <summary>The instructions the model follows in this conversation, or null for none.</summary>
    public string? SystemPrompt { get; set; }

    public string LastMessage
    {
        get => _lastMessage;
        set => SetProperty(ref _lastMessage, value);
    }

    public DateTime UpdatedAt
    {
        get => _updatedAt;
        set
        {
            if (SetProperty(ref _updatedAt, value))
            {
                OnPropertyChanged(nameof(FormattedTime));
            }
        }
    }

    public bool IsPinned
    {
        get => _isPinned;
        set => SetProperty(ref _isPinned, value);
    }

    public string? FolderName
    {
        get => _folderName;
        set => SetProperty(ref _folderName, value);
    }

    public int MessageCount
    {
        get => _messageCount;
        set => SetProperty(ref _messageCount, value);
    }

    /// <summary>
    /// How long ago the conversation last changed ("5m ago", then weeks, months and the date), in
    /// the user's language, worded like the dashboard's recent conversations.
    /// </summary>
    public string FormattedTime => FormatHelper.TimeAgoWithMonths(UpdatedAt);

    /// <summary>What a screen reader says for this row.</summary>
    public override string ToString() => Title;
}
