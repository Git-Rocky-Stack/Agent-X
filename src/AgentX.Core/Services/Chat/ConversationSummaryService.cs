using System.Text;
using System.Text.Json;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Constants;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Chat.Models;
using AgentX.Core.Services.Intelligence;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace AgentX.Core.Services.Chat;

/// <summary>
/// Builds and stores durable conversation summaries as immutable snapshots plus
/// a mutable per-conversation state row that tracks freshness.
/// </summary>
public sealed class ConversationSummaryService : IConversationSummaryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly ChatOptions SummaryChatOptions = new()
    {
        Temperature = 0.2,
        MaxTokens = 1024
    };

    private readonly AgentXDbContext _db;
    private readonly IAiService _aiService;
    private readonly IConversationThemeClusterService? _conversationThemeClusterService;
    private readonly ILogger _logger;

    public ConversationSummaryService(
        AgentXDbContext db,
        IAiService aiService,
        ILogger logger,
        IConversationThemeClusterService? conversationThemeClusterService = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _aiService = aiService ?? throw new ArgumentNullException(nameof(aiService));
        _conversationThemeClusterService = conversationThemeClusterService;
        _logger = logger?.ForContext<ConversationSummaryService>()
                  ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<string> GetConversationSummaryContextAsync(long conversationId, CancellationToken ct = default)
    {
        var summaryData = await _db.ConversationSummaryStates
            .AsNoTracking()
            .Where(state => state.ConversationId == conversationId && state.LatestSnapshotId != null)
            .Select(state => new
            {
                state.IsStale,
                state.PendingMessageCount,
                state.LastRefreshedAt,
                Snapshot = state.LatestSnapshot!
            })
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        if (summaryData?.Snapshot is null || string.IsNullOrWhiteSpace(summaryData.Snapshot.SummaryText))
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.AppendLine("[Durable Conversation Summary]");
        builder.AppendLine(summaryData.Snapshot.SummaryText.Trim());

        var keyPoints = ParseKeyPoints(summaryData.Snapshot.KeyPointsJson);
        if (keyPoints.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("Key points:");
            foreach (var keyPoint in keyPoints.Take(AppConstants.MaxConversationSummaryKeyPoints))
            {
                builder.Append("- ");
                builder.AppendLine(keyPoint);
            }
        }

        if (summaryData.IsStale)
        {
            builder.AppendLine();
            builder.Append("Freshness note: this snapshot may lag behind the latest thread");
            if (summaryData.PendingMessageCount > 0)
            {
                builder.Append($" ({summaryData.PendingMessageCount} newer message");
                if (summaryData.PendingMessageCount != 1)
                {
                    builder.Append('s');
                }
                builder.Append(" not yet folded in)");
            }
            builder.AppendLine(".");
        }

        return builder.ToString().Trim();
    }

    public async Task<ConversationSummaryInspection?> GetConversationSummaryInspectionAsync(
        long conversationId,
        CancellationToken ct = default)
    {
        var summaryData = await _db.ConversationSummaryStates
            .AsNoTracking()
            .Where(state => state.ConversationId == conversationId && state.LatestSnapshotId != null)
            .Select(state => new
            {
                state.ConversationId,
                state.IsStale,
                state.PendingMessageCount,
                state.LastRefreshedAt,
                Snapshot = state.LatestSnapshot!
            })
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        if (summaryData?.Snapshot is null)
        {
            return null;
        }

        return new ConversationSummaryInspection
        {
            ConversationId = summaryData.ConversationId,
            PreviewText = summaryData.Snapshot.PreviewText,
            SummaryText = summaryData.Snapshot.SummaryText,
            KeyPoints = ParseKeyPoints(summaryData.Snapshot.KeyPointsJson),
            GeneratedAt = summaryData.Snapshot.GeneratedAt,
            LastRefreshedAt = summaryData.LastRefreshedAt,
            IsStale = summaryData.IsStale,
            PendingMessageCount = summaryData.PendingMessageCount
        };
    }

    public async Task MarkConversationStaleAsync(
        long conversationId,
        bool forceFullRefresh = false,
        CancellationToken ct = default)
    {
        var conversation = await _db.Conversations
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null)
        {
            _logger.Debug("Skipping stale mark for missing conversation {ConversationId}", conversationId);
            return;
        }

        var state = await GetOrAddStateAsync(conversationId, ct).ConfigureAwait(false);

        if (conversation.MessageCount <= 0)
        {
            state.LastCoveredMessageCount = 0;
            state.PendingMessageCount = 0;
            state.IsStale = false;
            state.LatestSnapshotId = null;
            state.LastError = null;
        }
        else
        {
            if (forceFullRefresh || conversation.MessageCount < state.LastCoveredMessageCount)
            {
                state.LastCoveredMessageCount = 0;
            }

            state.PendingMessageCount = Math.Max(0, conversation.MessageCount - state.LastCoveredMessageCount);
            state.IsStale = state.LatestSnapshotId is null || forceFullRefresh || state.PendingMessageCount > 0;
        }

        state.LastRefreshRequestedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<bool> RefreshConversationSummaryAsync(long conversationId, CancellationToken ct = default)
    {
        var conversation = await _db.Conversations
            .AsNoTracking()
            .Include(c => c.Messages.OrderBy(m => m.SortOrder))
            .Include(c => c.SummaryState)
            .ThenInclude(s => s!.LatestSnapshot)
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null || conversation.Messages.Count == 0)
        {
            return false;
        }

        if (!_aiService.IsConnected)
        {
            _logger.Debug(
                "Skipping summary refresh for conversation {ConversationId}: AI service is not connected",
                conversationId);
            return false;
        }

        var messages = conversation.Messages.ToList();
        var state = conversation.SummaryState;
        var latestSnapshot = state?.LatestSnapshot;
        var coveredMessageCount = state?.LastCoveredMessageCount ?? 0;
        var isIncremental = latestSnapshot is not null
            && coveredMessageCount > 0
            && coveredMessageCount <= messages.Count;
        var requiresRefresh = state is null
            || state.IsStale
            || latestSnapshot is null
            || coveredMessageCount != messages.Count;

        if (!requiresRefresh)
        {
            return false;
        }

        var refreshStartedAt = DateTime.UtcNow;

        try
        {
            var transcript = isIncremental
                ? BuildTranscript(
                    messages.Skip(coveredMessageCount),
                    AppConstants.MaxConversationSummaryTailChars)
                : BuildTranscript(
                    messages,
                    AppConstants.MaxConversationSummarySourceChars);

            if (string.IsNullOrWhiteSpace(transcript))
            {
                return false;
            }

            var response = await _aiService.ChatAsync(
                [new ChatMessage
                {
                    Role = "user",
                    Content = BuildSummaryPrompt(conversation, latestSnapshot, transcript, isIncremental),
                    Timestamp = refreshStartedAt
                }],
                BuildSummarySystemPrompt(),
                SummaryChatOptions,
                ct).ConfigureAwait(false);

            var payload = ParsePayload(response);
            if (string.IsNullOrWhiteSpace(payload.Summary))
            {
                payload = payload with
                {
                    Summary = NormalizeText(response)
                };
            }

            var snapshot = new ConversationSummarySnapshotEntity
            {
                ConversationId = conversationId,
                SummaryText = payload.Summary,
                PreviewText = BuildPreviewText(payload.Preview, payload.Summary),
                KeyPointsJson = SerializeKeyPoints(payload.KeyPoints),
                CoveredMessageCount = messages.Count,
                GeneratedAt = refreshStartedAt,
                SourceConversationUpdatedAt = conversation.UpdatedAt,
                IsIncremental = isIncremental
            };

            if (!await SaveSnapshotAsync(snapshot, messages.Select(m => m.Id).ToList(), ct).ConfigureAwait(false))
            {
                _logger.Information(
                    "Dropped the new summary of conversation {ConversationId}: its messages were removed while it was written",
                    conversationId);
                return false;
            }

            _logger.Information(
                "Refreshed durable summary for conversation {ConversationId} with snapshot {SnapshotId} v{Version}",
                conversationId, snapshot.Id, snapshot.SnapshotVersion);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to refresh durable summary for conversation {ConversationId}", conversationId);
            await RecordFailureAsync(conversationId, refreshStartedAt, ex).ConfigureAwait(false);
            return false;
        }

        if (_conversationThemeClusterService is not null)
        {
            try
            {
                await _conversationThemeClusterService
                    .MaterializeConversationThemeAsync(conversationId, ct: ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warning(
                    ex,
                    "Failed to materialize conversation theme after summary refresh for conversation {ConversationId}",
                    conversationId);
            }
        }

        return true;
    }

    /// <summary>
    /// Saves a new snapshot and makes it the current one. The model needs seconds to minutes to
    /// write it, so the conversation is read again here: messages added meanwhile stay pending,
    /// and when a covered message is gone the snapshot is not saved at all and the conversation
    /// stays stale. The database gate is held so that no message can be saved between that check
    /// and the write.
    /// </summary>
    private async Task<bool> SaveSnapshotAsync(
        ConversationSummarySnapshotEntity snapshot,
        IReadOnlyList<long> coveredMessageIds,
        CancellationToken ct)
    {
        using var gate = _db.EnterDatabaseGate();

        var currentMessageIds = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == snapshot.ConversationId)
            .OrderBy(m => m.SortOrder)
            .Select(m => m.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        if (!currentMessageIds.Take(coveredMessageIds.Count).SequenceEqual(coveredMessageIds))
        {
            return false;
        }

        var newestVersion = await _db.ConversationSummarySnapshots
            .Where(s => s.ConversationId == snapshot.ConversationId)
            .MaxAsync(s => (int?)s.SnapshotVersion, ct)
            .ConfigureAwait(false) ?? 0;
        snapshot.SnapshotVersion = newestVersion + 1;

        var state = await GetOrAddStateAsync(snapshot.ConversationId, ct).ConfigureAwait(false);

        state.LatestSnapshot = snapshot;
        state.LatestSnapshotVersion = snapshot.SnapshotVersion;
        state.LastCoveredMessageCount = coveredMessageIds.Count;
        state.PendingMessageCount = currentMessageIds.Count - coveredMessageIds.Count;
        state.IsStale = state.PendingMessageCount > 0;
        state.LastRefreshAttemptedAt = snapshot.GeneratedAt;
        state.LastRefreshedAt = snapshot.GeneratedAt;
        state.LastError = null;
        state.ConsecutiveFailureCount = 0;

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return true;
    }

    private async Task RecordFailureAsync(long conversationId, DateTime attemptedAt, Exception failure)
    {
        using var gate = _db.EnterDatabaseGate();

        if (!await _db.Conversations.AnyAsync(c => c.Id == conversationId).ConfigureAwait(false))
        {
            return;
        }

        var state = await GetOrAddStateAsync(conversationId, CancellationToken.None).ConfigureAwait(false);
        state.IsStale = true;
        state.LastRefreshAttemptedAt = attemptedAt;
        state.LastError = TrimForStorage(failure.Message, 500);
        state.ConsecutiveFailureCount += 1;
        await _db.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task<ConversationSummaryStateEntity> GetOrAddStateAsync(long conversationId, CancellationToken ct)
    {
        var state = await _db.ConversationSummaryStates
            .FirstOrDefaultAsync(s => s.ConversationId == conversationId, ct)
            .ConfigureAwait(false);

        if (state is null)
        {
            state = new ConversationSummaryStateEntity
            {
                ConversationId = conversationId
            };
            _db.ConversationSummaryStates.Add(state);
        }

        return state;
    }

    public async Task<int> RefreshStaleSummariesAsync(int maxConversations = 4, CancellationToken ct = default)
    {
        if (maxConversations <= 0 || !_aiService.IsConnected)
        {
            return 0;
        }

        var candidates = await (
            from conversation in _db.Conversations.AsNoTracking()
            join state in _db.ConversationSummaryStates.AsNoTracking()
                on conversation.Id equals state.ConversationId into stateGroup
            from state in stateGroup.DefaultIfEmpty()
            where conversation.MessageCount > 0
               && (state == null || state.LatestSnapshotId == null || state.IsStale)
            orderby state!.LastRefreshRequestedAt descending,
                conversation.UpdatedAt descending
            select conversation.Id)
            .Take(maxConversations)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var refreshedCount = 0;
        foreach (var conversationId in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (await RefreshConversationSummaryAsync(conversationId, ct).ConfigureAwait(false))
            {
                refreshedCount++;
            }
        }

        return refreshedCount;
    }

    private static string BuildSummarySystemPrompt()
    {
        return """
               You maintain durable summaries for chat conversations.

               Return a single valid JSON object only.
               Do not include markdown, commentary, or code fences.

               Required schema:
               {
                 "summary": "<2-4 sentence durable summary>",
                 "preview": "<single concise preview sentence>",
                 "keyPoints": ["<short point>", "<short point>"]
               }

               Rules:
               - Focus on durable goals, decisions, constraints, and active threads.
               - Omit greetings and filler.
               - Keep keyPoints to at most 5 items.
               - If the transcript changes prior conclusions, reflect the latest state.
               """;
    }

    private static string BuildSummaryPrompt(
        ConversationEntity conversation,
        ConversationSummarySnapshotEntity? latestSnapshot,
        string transcript,
        bool incremental)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"CONVERSATION TITLE: {conversation.Title}");
        builder.AppendLine($"MODEL: {conversation.ModelId}");
        builder.AppendLine($"UPDATED AT (UTC): {conversation.UpdatedAt:O}");
        builder.AppendLine();

        if (incremental && latestSnapshot is not null)
        {
            builder.AppendLine("EXISTING SUMMARY:");
            builder.AppendLine(latestSnapshot.SummaryText);
            builder.AppendLine();
            builder.AppendLine("NEW TRANSCRIPT TAIL:");
        }
        else
        {
            builder.AppendLine("FULL TRANSCRIPT:");
        }

        builder.AppendLine(transcript);
        builder.AppendLine();
        builder.AppendLine("Return the JSON summary object now.");
        return builder.ToString();
    }

    private static string BuildTranscript(IEnumerable<MessageEntity> messages, int maxChars)
    {
        var orderedMessages = messages
            .OrderBy(m => m.SortOrder)
            .ToList();

        if (orderedMessages.Count == 0)
        {
            return string.Empty;
        }

        var lines = new List<string>(orderedMessages.Count);
        var totalChars = 0;

        for (var i = orderedMessages.Count - 1; i >= 0; i--)
        {
            var message = orderedMessages[i];
            var content = NormalizeText(message.Content);
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            var line = $"[{message.SortOrder}] {message.Role}: {content}";
            var projectedChars = totalChars + line.Length + Environment.NewLine.Length;
            if (lines.Count > 0 && projectedChars > maxChars)
            {
                break;
            }

            lines.Add(line);
            totalChars = projectedChars;
        }

        lines.Reverse();
        return string.Join(Environment.NewLine, lines);
    }

    private static ConversationSummaryPayload ParsePayload(string rawResponse)
    {
        var normalized = NormalizeJsonEnvelope(rawResponse);

        try
        {
            var parsed = JsonSerializer.Deserialize<ConversationSummaryPayload>(normalized, JsonOptions);
            if (parsed is not null)
            {
                return parsed with
                {
                    Summary = NormalizeText(parsed.Summary),
                    Preview = NormalizeText(parsed.Preview),
                    KeyPoints = NormalizeKeyPoints(parsed.KeyPoints)
                };
            }
        }
        catch (JsonException)
        {
            // Fall through to plain-text fallback.
        }

        return new ConversationSummaryPayload(
            NormalizeText(rawResponse),
            string.Empty,
            Array.Empty<string>());
    }

    private static IReadOnlyList<string> NormalizeKeyPoints(IReadOnlyList<string>? keyPoints)
    {
        if (keyPoints is null || keyPoints.Count == 0)
        {
            return Array.Empty<string>();
        }

        return keyPoints
            .Select(NormalizeText)
            .Where(point => !string.IsNullOrWhiteSpace(point))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(AppConstants.MaxConversationSummaryKeyPoints)
            .ToList();
    }

    private static IReadOnlyList<string> ParseKeyPoints(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<string>();
        }

        try
        {
            var points = JsonSerializer.Deserialize<List<string>>(json, JsonOptions);
            return points is null
                ? Array.Empty<string>()
                : points.Where(point => !string.IsNullOrWhiteSpace(point)).ToList();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    private static string SerializeKeyPoints(IReadOnlyList<string> keyPoints)
    {
        return JsonSerializer.Serialize(NormalizeKeyPoints(keyPoints), JsonOptions);
    }

    private static string BuildPreviewText(string preview, string summary)
    {
        var source = !string.IsNullOrWhiteSpace(preview)
            ? preview
            : summary;

        return Excerpt.Cut(Excerpt.Plain(source), AppConstants.MaxConversationSummaryPreviewChars);
    }

    private static string NormalizeJsonEnvelope(string rawResponse)
    {
        var normalized = rawResponse.Trim();
        if (normalized.StartsWith("```", StringComparison.Ordinal))
        {
            var firstBrace = normalized.IndexOf('{');
            var lastBrace = normalized.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
            {
                normalized = normalized[firstBrace..(lastBrace + 1)];
            }
        }

        return normalized;
    }

    private static string NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return string.Join(
            " ",
            value.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Trim();
    }

    private static string TrimForStorage(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength];
    }

    private sealed record ConversationSummaryPayload(
        string Summary,
        string Preview,
        IReadOnlyList<string> KeyPoints)
    {
        public ConversationSummaryPayload() : this(string.Empty, string.Empty, Array.Empty<string>())
        {
        }
    }
}
