namespace AgentX.Core.Services.Chat;

using AgentX.Core.Data.Entities;

/// <summary>
/// Manages conversation and message persistence. Provides CRUD operations
/// for conversations and their associated messages via EF Core.
/// </summary>
public interface IConversationService
{
    /// <summary>
    /// Creates a new conversation with optional title, system prompt, and model.
    /// </summary>
    Task<ConversationEntity> CreateConversationAsync(
        string? title = null,
        string? systemPrompt = null,
        string? modelId = null);

    /// <summary>
    /// Retrieves a conversation by ID, including its messages.
    /// </summary>
    Task<ConversationEntity?> GetConversationAsync(long conversationId);

    /// <summary>
    /// Returns all conversations ordered by UpdatedAt descending.
    /// </summary>
    /// <param name="includeArchived">When false (default), archived conversations are excluded.</param>
    Task<IReadOnlyList<ConversationEntity>> GetAllConversationsAsync(bool includeArchived = false);

    /// <summary>
    /// Returns the most recently updated conversations ordered newest first.
    /// Used by overview surfaces that only need a small recent slice.
    /// </summary>
    Task<IReadOnlyList<ConversationEntity>> GetRecentConversationsAsync(
        int limit = 5,
        bool includeArchived = false,
        CancellationToken ct = default);

    /// <summary>
    /// Searches conversations by title or message content matching the query.
    /// </summary>
    Task<IReadOnlyList<ConversationEntity>> SearchConversationsAsync(string query);

    /// <summary>
    /// Updates the title of an existing conversation.
    /// </summary>
    Task UpdateConversationTitleAsync(long conversationId, string title);

    /// <summary>
    /// Sets the instructions the model follows in a conversation from its next answer on.
    /// Null or blank text removes them.
    /// </summary>
    /// <exception cref="InvalidOperationException">The conversation does not exist.</exception>
    Task SetSystemPromptAsync(long conversationId, string? systemPrompt);

    /// <summary>
    /// Toggles the pinned state of a conversation.
    /// </summary>
    Task TogglePinAsync(long conversationId);

    /// <summary>
    /// Archives a conversation, hiding it from the default list.
    /// </summary>
    Task ArchiveConversationAsync(long conversationId);

    /// <summary>
    /// Permanently deletes a conversation and all its messages.
    /// </summary>
    Task DeleteConversationAsync(long conversationId);

    /// <summary>
    /// Returns all messages for a conversation, ordered by SortOrder ascending.
    /// </summary>
    Task<IReadOnlyList<MessageEntity>> GetMessagesAsync(long conversationId);

    /// <summary>
    /// Adds a new message to a conversation and updates conversation metadata.
    /// </summary>
    /// <param name="conversationId">The target conversation.</param>
    /// <param name="role">Message role: "user", "assistant", or "system".</param>
    /// <param name="content">The message content.</param>
    /// <param name="tokenCount">Optional estimated token count for the message.</param>
    /// <param name="generationTimeMs">Optional generation time in milliseconds (for assistant messages).</param>
    /// <param name="modelId">The model that wrote an assistant message.</param>
    /// <param name="citationsJson">
    /// The sources an assistant message cites, in the <see cref="MessageCitations"/> format.
    /// </param>
    Task AddMessageAsync(
        long conversationId,
        string role,
        string content,
        int? tokenCount = null,
        double? generationTimeMs = null,
        string? modelId = null,
        string? citationsJson = null);

    /// <summary>
    /// Deletes a specific message by ID and updates conversation metadata.
    /// </summary>
    Task DeleteMessageAsync(long messageId);

    /// <summary>
    /// Updates the content of an existing message. Used for message editing.
    /// </summary>
    Task UpdateMessageContentAsync(long messageId, string newContent);

    /// <summary>
    /// Deletes a message and every message after it in the same conversation, updating the
    /// conversation metadata in one save. Used when an edited prompt is resent: the edited row
    /// goes too, because sending persists the new text as a fresh message.
    /// </summary>
    /// <returns>The number of messages deleted; 0 when the message is not in the conversation.</returns>
    Task<int> DeleteMessageAndFollowingAsync(long conversationId, long messageId);

    /// <summary>
    /// Returns the count of non-archived conversations.
    /// </summary>
    Task<int> GetConversationCountAsync();

    /// <summary>
    /// Returns the sum of TokensUsed across all conversations.
    /// </summary>
    Task<long> GetTotalTokensUsedAsync();

    // -- Folder / Tag Organization -------------------------------

    /// <summary>
    /// Sets or clears the folder name for a conversation.
    /// Pass null to remove the conversation from any folder.
    /// </summary>
    Task SetConversationFolderAsync(long conversationId, string? folderName);

    /// <summary>
    /// Returns all distinct folder names currently in use across conversations.
    /// </summary>
    Task<IReadOnlyList<string>> GetAllFolderNamesAsync();

    /// <summary>
    /// Assigns a tag to a conversation via the junction table.
    /// </summary>
    Task AddTagToConversationAsync(long conversationId, long tagId);

    /// <summary>
    /// Removes a tag assignment from a conversation.
    /// </summary>
    Task RemoveTagFromConversationAsync(long conversationId, long tagId);

    /// <summary>
    /// Returns all conversations that belong to the specified folder.
    /// </summary>
    Task<IReadOnlyList<ConversationEntity>> GetConversationsByFolderAsync(string folderName);
}
