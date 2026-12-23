using AgentX.Core.Search.Models;

namespace AgentX.App.ViewModels.Coordinators;

/// <summary>
/// What the chat page does with stored conversations: listing, opening, pinning, filing and
/// deleting them. Nothing here throws: a failure goes to the log, and the return value says that
/// there was one, so the page can tell the user.
/// </summary>
public interface IConversationCoordinator
{
    /// <summary>
    /// The conversations, pinned ones first and then the latest.
    /// </summary>
    /// <param name="search">Words to find in titles and messages; null or blank for every conversation.</param>
    /// <returns>The conversations, or null when they could not be read.</returns>
    Task<IReadOnlyList<ConversationSummary>?> LoadConversationsAsync(string? search = null);

    /// <summary>
    /// Loads one conversation's summary by ID, whether or not it is in the loaded list.
    /// </summary>
    /// <returns>The summary, or null when the conversation does not exist or cannot be read.</returns>
    Task<ConversationSummary?> LoadConversationSummaryAsync(long conversationId);

    /// <summary>
    /// The messages of a conversation in their order, with the rating given to each answer.
    /// </summary>
    /// <returns>The messages, or null when they could not be read.</returns>
    Task<IReadOnlyList<MessageSummary>?> LoadMessagesAsync(long conversationId);

    /// <summary>The names of the folders conversations are in.</summary>
    Task<IReadOnlyList<string>> LoadFolderNamesAsync();

    /// <summary>
    /// Moves a conversation to a folder; null takes it out of the one it is in.
    /// </summary>
    /// <returns>True when it was moved.</returns>
    Task<bool> SetConversationFolderAsync(long conversationId, string? folder);

    /// <summary>
    /// Toggles the pinned state of a conversation.
    /// </summary>
    /// <returns>True when the pinned state was changed; false when the update failed.</returns>
    Task<bool> TogglePinAsync(long conversationId);

    /// <summary>
    /// Stores the instructions the model follows in a conversation; null removes them.
    /// </summary>
    /// <returns>True when they were stored.</returns>
    Task<bool> SetSystemPromptAsync(long conversationId, string? systemPrompt);

    /// <summary>
    /// Deletes a conversation by ID. Its branches are kept and promoted in its place.
    /// </summary>
    /// <returns>True when the conversation was deleted; false when the delete failed.</returns>
    Task<bool> DeleteConversationAsync(long conversationId);

    /// <summary>
    /// Deletes a persisted message and every message after it. Used before an edited prompt
    /// is resent, since the resend persists the new text as a fresh message.
    /// </summary>
    /// <returns>True when the messages were deleted; false when the id is not persisted in
    /// the conversation or the delete failed, in which case nothing was removed.</returns>
    Task<bool> DeleteMessageAndFollowingAsync(long conversationId, long messageId);
}

/// <summary>
/// Lightweight summary of a conversation for sidebar display.
/// Decoupled from entity types so the coordinator doesn't leak DB concerns.
/// </summary>
public sealed class ConversationSummary
{
    public long Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public DateTime UpdatedAt { get; init; }
    public bool IsPinned { get; init; }
    public int MessageCount { get; init; }
    public string? FolderName { get; init; }

    /// <summary>The instructions the model follows in this conversation, or null for none.</summary>
    public string? SystemPrompt { get; init; }
}

/// <summary>
/// Lightweight summary of a message for coordinator-to-ViewModel transfer.
/// The ViewModel maps these into ChatMessageItem instances for UI binding.
/// </summary>
public sealed class MessageSummary
{
    public long MessageId { get; init; }
    public long ConversationId { get; init; }
    public int SortOrder { get; init; }
    public string Role { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public DateTime Timestamp { get; init; }
    public int TokenCount { get; init; }
    public double GenerationTimeMs { get; init; }
    public string FeedbackRating { get; init; } = "none";

    /// <summary>The web sources saved with an assistant message (Research Mode).</summary>
    public IReadOnlyList<WebCitation> WebCitations { get; init; } = Array.Empty<WebCitation>();
}
