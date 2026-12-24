using AgentX.Core.Services.Chat.Models;

namespace AgentX.App.ViewModels.Coordinators;

/// <summary>
/// Coordinates conversation branching operations: creating forks, loading branch trees,
/// switching between branches, merging insights, and deleting branches.
/// The coordinator owns the business logic; the ChatViewModel subscribes to events
/// for UI state synchronization.
/// </summary>
public interface IBranchingCoordinator
{
    /// <summary>
    /// Raised when a notification should be shown to the user.
    /// </summary>
    event EventHandler<NotificationRequestEventArgs>? NotificationRequested;

    /// <summary>
    /// Creates a branch from the specified message in the given conversation.
    /// </summary>
    /// <param name="conversationId">The source conversation to branch from.</param>
    /// <param name="messageId">The message ID at which to fork.</param>
    /// <param name="label">Optional label for the branch.</param>
    /// <returns>The id of the conversation that is the new branch, or null on failure.</returns>
    Task<long?> BranchFromMessageAsync(long conversationId, long messageId, string? label);

    /// <summary>
    /// Loads the full branch tree for a conversation.
    /// </summary>
    /// <param name="conversationId">The root conversation ID.</param>
    /// <returns>The branch tree, or null if no branches exist or on error.</returns>
    Task<ConversationBranchTree?> LoadBranchTreeAsync(long conversationId);

    /// <summary>
    /// Adds what a branch says beyond the conversation it was made from to the end of that one.
    /// </summary>
    /// <returns>False when nothing was added, because there was nothing to add or it failed; the user has been told.</returns>
    Task<bool> MergeToMainAsync(long branchConversationId, long mainConversationId);

    /// <summary>
    /// Deletes a branch with its messages and every branch made from it.
    /// </summary>
    /// <returns>False when it could not be deleted; the user has been told.</returns>
    Task<bool> DeleteBranchAsync(long branchConversationId);
}
