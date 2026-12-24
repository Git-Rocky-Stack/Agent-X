using AgentX.Core.Services.Chat.Models;

namespace AgentX.Core.Services.Chat;

/// <summary>
/// Persists message embeddings and performs bounded semantic recall over
/// historical conversation messages.
/// </summary>
public interface IConversationRecallService
{
    /// <summary>
    /// Has a saved message embedded in the background and returns at once. Messages are embedded
    /// one after the other; one that could not be embedded is tried again later.
    /// </summary>
    void EmbedInBackground(long messageId);

    /// <summary>
    /// Backfills embeddings for a bounded set of recent conversations that still
    /// contain recall-eligible messages without embeddings.
    /// </summary>
    Task<int> RefreshRecentConversationEmbeddingsAsync(
        int maxConversations = 4,
        CancellationToken ct = default);

    /// <summary>
    /// Searches persisted message embeddings for semantically relevant past
    /// messages. Results are ordered by descending similarity.
    /// </summary>
    Task<IReadOnlyList<ConversationRecallResult>> SearchRelevantMessagesAsync(
        string query,
        int maxResults = 6,
        float minSimilarity = 0.65f,
        long? excludeConversationId = null,
        CancellationToken ct = default);
}
