using System.Linq;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Feedback;
using Serilog;

namespace AgentX.App.ViewModels.Coordinators;

/// <inheritdoc cref="IConversationCoordinator"/>
public sealed class ConversationCoordinator : IConversationCoordinator
{
    private readonly IConversationService _conversationService;
    private readonly IFeedbackService _feedbackService;

    public ConversationCoordinator(
        IConversationService conversationService,
        IFeedbackService feedbackService)
    {
        _conversationService = conversationService;
        _feedbackService = feedbackService;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationSummary>?> LoadConversationsAsync(string? search = null)
    {
        try
        {
            // SQLite answers on the thread that asks, and the page must not wait for it
            return await Task.Run(async () =>
            {
                var conversations = string.IsNullOrWhiteSpace(search)
                    ? await _conversationService.GetAllConversationsAsync()
                    : await _conversationService.SearchConversationsAsync(search.Trim());
                return conversations.Select(Summarize).ToList();
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the conversations");
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<ConversationSummary?> LoadConversationSummaryAsync(long conversationId)
    {
        try
        {
            return await _conversationService.GetConversationAsync(conversationId) is { } conversation
                ? Summarize(conversation)
                : null;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load conversation {ConversationId}", conversationId);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MessageSummary>?> LoadMessagesAsync(long conversationId)
    {
        try
        {
            return await Task.Run(() => ReadMessagesAsync(conversationId));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load messages for conversation {ConversationId}", conversationId);
            return null;
        }
    }

    private async Task<List<MessageSummary>> ReadMessagesAsync(long conversationId)
    {
        var messages = new List<MessageSummary>();
        foreach (var message in await _conversationService.GetMessagesAsync(conversationId))
        {
            messages.Add(new MessageSummary
            {
                MessageId = message.Id,
                ConversationId = message.ConversationId,
                SortOrder = message.SortOrder,
                Role = message.Role,
                Content = message.Content,
                Timestamp = message.Timestamp,
                TokenCount = message.TokenCount,
                GenerationTimeMs = message.GenerationTimeMs ?? 0,
                FeedbackRating = message.Role == "assistant" ? await RatingOfAsync(message.Id) : "none",
                WebCitations = MessageCitations.ParseWebCitations(message.CitationsJson)
            });
        }

        return messages;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> LoadFolderNamesAsync()
    {
        try
        {
            return await _conversationService.GetAllFolderNamesAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load folder names");
            return [];
        }
    }

    /// <inheritdoc />
    public Task<bool> SetConversationFolderAsync(long conversationId, string? folder) =>
        TryAsync(() => _conversationService.SetConversationFolderAsync(conversationId, folder), "move", conversationId);

    /// <inheritdoc />
    public Task<bool> TogglePinAsync(long conversationId) =>
        TryAsync(() => _conversationService.TogglePinAsync(conversationId), "pin or unpin", conversationId);

    /// <inheritdoc />
    public Task<bool> SetSystemPromptAsync(long conversationId, string? systemPrompt) =>
        TryAsync(() => _conversationService.SetSystemPromptAsync(conversationId, systemPrompt), "set the system prompt of", conversationId);

    /// <inheritdoc />
    public Task<bool> DeleteConversationAsync(long conversationId) =>
        TryAsync(() => _conversationService.DeleteConversationAsync(conversationId), "delete", conversationId);

    /// <inheritdoc />
    public async Task<bool> DeleteMessageAndFollowingAsync(long conversationId, long messageId)
    {
        if (messageId <= 0)
        {
            return false;
        }

        try
        {
            return await _conversationService.DeleteMessageAndFollowingAsync(conversationId, messageId) > 0;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to delete message {MessageId} and the messages after it in conversation {ConversationId}",
                messageId, conversationId);
            return false;
        }
    }

    private static async Task<bool> TryAsync(Func<Task> change, string what, long conversationId)
    {
        try
        {
            await change();
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to {What} conversation {ConversationId}", what, conversationId);
            return false;
        }
    }

    /// <summary>The rating the user gave an answer. An answer is shown without one when it cannot be read.</summary>
    private async Task<string> RatingOfAsync(long messageId)
    {
        try
        {
            return (await _feedbackService.GetFeedbackForMessageAsync(messageId))?.Rating ?? "none";
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load the rating of message {MessageId}", messageId);
            return "none";
        }
    }

    private static ConversationSummary Summarize(ConversationEntity conversation) => new()
    {
        Id = conversation.Id,
        Title = conversation.Title,
        UpdatedAt = conversation.UpdatedAt,
        IsPinned = conversation.IsPinned,
        MessageCount = conversation.MessageCount,
        FolderName = conversation.FolderName,
        SystemPrompt = conversation.SystemPrompt
    };
}
