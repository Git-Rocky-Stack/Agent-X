using AgentX.Core.AI.Context;
using AgentX.Core.Helpers;

namespace AgentX.Core.Services.Chat.Models;

/// <summary>
/// Latest in-memory inspection snapshot for one conversation's assembled chat
/// context. This is intentionally ephemeral and is not persisted. Its story and
/// explanations are worded in the user's language through <see cref="FormatHelper.LocalizedText"/>
/// (English until the app sets it).
/// </summary>
public sealed record ChatContextInspectionSnapshot
{
    public long ConversationId { get; init; }
    public DateTime CapturedAt { get; init; }
    public string CurrentQuery { get; init; } = string.Empty;
    public ContextAssemblyDiagnostics Diagnostics { get; init; } = new();
    public ConversationSummaryInspection? Summary { get; init; }
    public IReadOnlyList<ChatContextRecallInspectionItem> RecallMatches { get; init; } = Array.Empty<ChatContextRecallInspectionItem>();
    public string AssemblyExplanation { get; init; } = string.Empty;
    public string CompressionExplanation { get; init; } = string.Empty;
    public string RecallExplanation { get; init; } = string.Empty;
    public bool HasLimitedVisibility { get; init; }
    public string? LimitedVisibilityReason { get; init; }
    public string ContextStoryText => BuildContextStoryText(this);

    public static ChatContextInspectionSnapshot CreateLimited(
        long conversationId,
        string currentQuery,
        string reason)
    {
        var words = LocalizedWords.Current;
        return new()
        {
            ConversationId = conversationId,
            CapturedAt = DateTime.UtcNow,
            CurrentQuery = currentQuery,
            HasLimitedVisibility = true,
            LimitedVisibilityReason = reason,
            AssemblyExplanation = words.GetString(
                "Chat_ExplainAssemblyLimited",
                "How messages were chosen was not recorded for this answer."),
            RecallExplanation = words.GetString(
                "Chat_ExplainRecallLimited",
                "Whether other conversations were used was not recorded.")
        };
    }

    /// <summary>
    /// What an answer was built from beyond the messages of its own conversation, one short sentence
    /// for each part. Empty when there was nothing else, or when it was not recorded.
    /// </summary>
    private static string BuildContextStoryText(ChatContextInspectionSnapshot snapshot)
    {
        var words = LocalizedWords.Current;

        if (snapshot.HasLimitedVisibility)
        {
            return string.Empty;
        }

        if (snapshot.Diagnostics.UsedLegacyFallback)
        {
            return words.GetString("Chat_StoryLegacy", "Used the newest messages that fit.");
        }

        var sentences = new List<string>(3);

        if (snapshot.Diagnostics.UsedLexicalFallback)
        {
            sentences.Add(words.GetString(
                "Chat_StoryLeadLexical", "Picked messages from this conversation by matching words."));
        }
        else if (snapshot.Summary is { } summary)
        {
            sentences.Add(summary switch
            {
                { IsStale: true, PendingMessageCount: > 0 } => words.GetString(
                    "Chat_StoryLeadStaleMessages",
                    "Used the conversation summary. Newer messages not in it: {0}.",
                    summary.PendingMessageCount),
                { IsStale: true } => words.GetString(
                    "Chat_StoryLeadStale",
                    "Used the conversation summary, which is out of date."),
                _ => words.GetString("Chat_StoryLeadCurrent", "Used the conversation summary.")
            });
        }

        if (snapshot.RecallMatches.Count > 0)
        {
            sentences.Add(words.GetString(
                "Chat_StoryRecall", "Messages from other conversations: {0}.", snapshot.RecallMatches.Count));
        }

        if (snapshot.Diagnostics.AddedOverflowSummary)
        {
            sentences.Add(words.GetString("Chat_StoryOverflow", "Older messages were shortened to fit."));
        }

        return string.Join(' ', sentences);
    }
}

/// <summary>
/// Structured durable summary state for chat-side inspection.
/// </summary>
public sealed record ConversationSummaryInspection
{
    public long ConversationId { get; init; }
    public string PreviewText { get; init; } = string.Empty;
    public string SummaryText { get; init; } = string.Empty;
    public IReadOnlyList<string> KeyPoints { get; init; } = Array.Empty<string>();
    public DateTime GeneratedAt { get; init; }
    public DateTime? LastRefreshedAt { get; init; }
    public bool IsStale { get; init; }
    public int PendingMessageCount { get; init; }
}

/// <summary>
/// Chat-facing projection of a recalled message actually included in the
/// assembled context.
/// </summary>
public sealed record ChatContextRecallInspectionItem
{
    public long ConversationId { get; init; }
    public long MessageId { get; init; }
    public string ConversationTitle { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string ContentPreview { get; init; } = string.Empty;
    public DateTime Timestamp { get; init; }
    public float Similarity { get; init; }
}

/// <summary>Why a user-triggered summary refresh wrote nothing. The caller words it.</summary>
public enum ConversationSummaryRefreshFailure
{
    /// <summary>The refresh ran and failed; the previous summary stands. The log has the reason.</summary>
    Failed,

    /// <summary>There is no summary service to run it.</summary>
    Unavailable,

    /// <summary>The refresh ran, but no summary came out of it.</summary>
    NoSummaryWritten
}

/// <summary>
/// Result of a user-triggered durable summary refresh for one conversation.
/// Carries the latest cached inspection snapshot when available.
/// </summary>
public sealed record ConversationSummaryRefreshResult
{
    public bool Succeeded { get; init; }
    public ChatContextInspectionSnapshot? Snapshot { get; init; }
    public ConversationSummaryRefreshFailure? FailureReason { get; init; }

    public static ConversationSummaryRefreshResult Success(ChatContextInspectionSnapshot snapshot) =>
        new()
        {
            Succeeded = true,
            Snapshot = snapshot
        };

    public static ConversationSummaryRefreshResult Failure(
        ChatContextInspectionSnapshot? snapshot,
        ConversationSummaryRefreshFailure reason) =>
        new()
        {
            Succeeded = false,
            Snapshot = snapshot,
            FailureReason = reason
        };
}
