using System.Globalization;
using System.Threading.Channels;
using AgentX.Core.AI;
using AgentX.Core.Data;
using AgentX.Core.Data.Entities;
using AgentX.Core.Helpers;
using AgentX.Core.Mathematics;
using AgentX.Core.Services.Chat.Models;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace AgentX.Core.Services.Chat;

/// <summary>
/// Stores per-message embeddings for durable semantic recall and exposes a
/// bounded similarity search over historical conversation messages.
/// <para>
/// New messages are embedded by one background worker, one after the other. What it does not get
/// to (the model did not answer, the app closed) has no embedding in the database, and that is
/// how it is found again: once the model has answered, the worker catches up on such messages,
/// and <see cref="RefreshRecentConversationEmbeddingsAsync"/> does too.
/// </para>
/// </summary>
public sealed class ConversationRecallService : IConversationRecallService, IAsyncDisposable
{
    private const int MaxPreviewChars = 220;
    private const int MaxEmbeddingSourceChars = 4000;

    /// <summary>How many older messages the worker embeds at a time, so an import does not keep the model busy.</summary>
    private const int CatchUpLimit = 32;

    /// <summary>How many stored embeddings a search holds in memory at once.</summary>
    private const int SearchPageSize = 500;

    private readonly AgentXDbContext _db;
    private readonly IEmbeddingService _embeddingService;
    private readonly ILogger _logger;

    private readonly Channel<long> _newMessages = Channel.CreateUnbounded<long>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _worker;

    public ConversationRecallService(
        AgentXDbContext db,
        IEmbeddingService embeddingService,
        ILogger logger)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _embeddingService = embeddingService ?? throw new ArgumentNullException(nameof(embeddingService));
        _logger = logger?.ForContext<ConversationRecallService>()
                  ?? throw new ArgumentNullException(nameof(logger));
        _worker = Task.Run(EmbedNewMessagesAsync);
    }

    /// <inheritdoc />
    public void EmbedInBackground(long messageId) => _newMessages.Writer.TryWrite(messageId);

    /// <summary>Stops the worker and waits for it, so that it never uses a database that is gone.</summary>
    public async ValueTask DisposeAsync()
    {
        _newMessages.Writer.TryComplete();
        await _shutdown.CancelAsync().ConfigureAwait(false);
        try
        {
            await _worker.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            // A model that ignores the cancellation must not hold the app open.
            _logger.Warning(ex, "Embedding messages did not stop in time");
        }
    }

    private async Task EmbedNewMessagesAsync()
    {
        var ct = _shutdown.Token;
        var mayHaveMissed = true;

        try
        {
            await foreach (var messageId in _newMessages.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await EmbedMissingAsync(_db.Messages.Where(m => m.Id == messageId), ct).ConfigureAwait(false);
                    if (mayHaveMissed)
                    {
                        mayHaveMissed = false;
                        await EmbedMissingAsync(_db.Messages, ct).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    mayHaveMissed = true;
                    _logger.Warning(ex, "Embedding stopped at message {MessageId}; what is missing is tried again later", messageId);
                }
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested)
        {
            _logger.Debug(ex, "Embedding messages stopped because the app is closing");
        }
    }

    /// <summary>
    /// Embeds the newest of <paramref name="messages"/> that have no embedding, in the order they
    /// were written. Works past the change tracker, which belongs to the flows that edit messages.
    /// </summary>
    private async Task EmbedMissingAsync(IQueryable<MessageEntity> messages, CancellationToken ct)
    {
        var missing = await messages
            .AsNoTracking()
            .Where(m => (m.Role == "user" || m.Role == "assistant")
                        && m.Content != string.Empty
                        && m.Embedding == null)
            .OrderByDescending(m => m.Id)
            .Take(CatchUpLimit)
            .Select(m => new { m.Id, m.Content })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (var message in missing.Where(m => !string.IsNullOrWhiteSpace(m.Content)).OrderBy(m => m.Id))
        {
            var embedding = await _embeddingService
                .EmbedAsync(NormalizeEmbeddingSource(message.Content), ct)
                .ConfigureAwait(false);
            await StoreEmbeddingAsync(message.Id, embedding, ct).ConfigureAwait(false);
        }
    }

    private async Task StoreEmbeddingAsync(long messageId, float[] embedding, CancellationToken ct)
    {
        var stored = SerializeEmbedding(embedding);
        var model = _embeddingService.ModelName;
        var dimensions = embedding.Length;
        var embeddedAt = DateTime.UtcNow;

        await _db.Messages
            .Where(m => m.Id == messageId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(m => m.Embedding, stored)
                    .SetProperty(m => m.EmbeddingModel, model)
                    .SetProperty(m => m.EmbeddingDimensions, dimensions)
                    .SetProperty(m => m.EmbeddedAt, embeddedAt),
                ct)
            .ConfigureAwait(false);
    }

    private async Task<int> RefreshConversationEmbeddingsAsync(long conversationId, CancellationToken ct)
    {
        var messages = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.Embedding == null)
            .OrderBy(m => m.SortOrder)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var targets = messages.Where(IsEligibleForRecall).ToList();
        if (targets.Count == 0)
        {
            return 0;
        }

        try
        {
            var embeddings = await _embeddingService
                .EmbedBatchAsync(targets.Select(m => NormalizeEmbeddingSource(m.Content)).ToList(), ct)
                .ConfigureAwait(false);

            var refreshCount = Math.Min(targets.Count, embeddings.Count);
            for (var i = 0; i < refreshCount; i++)
            {
                await StoreEmbeddingAsync(targets[i].Id, embeddings[i], ct).ConfigureAwait(false);
            }

            return refreshCount;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.Warning(ex, "Failed to refresh conversation embeddings for conversation {ConversationId}", conversationId);
            return 0;
        }
    }

    public async Task<int> RefreshRecentConversationEmbeddingsAsync(
        int maxConversations = 4,
        CancellationToken ct = default)
    {
        var normalizedLimit = Math.Max(1, maxConversations);

        var conversationIds = await _db.Conversations
            .AsNoTracking()
            .Where(c => c.Messages.Any(m =>
                (m.Role == "user" || m.Role == "assistant")
                && m.Content != string.Empty
                && m.Embedding == null))
            .OrderByDescending(c => c.UpdatedAt)
            .Select(c => c.Id)
            .Take(normalizedLimit)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var refreshCount = 0;
        foreach (var conversationId in conversationIds)
        {
            refreshCount += await RefreshConversationEmbeddingsAsync(conversationId, ct).ConfigureAwait(false);
        }

        return refreshCount;
    }

    public async Task<IReadOnlyList<ConversationRecallResult>> SearchRelevantMessagesAsync(
        string query,
        int maxResults = 6,
        float minSimilarity = 0.65f,
        long? excludeConversationId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<ConversationRecallResult>();
        }

        float[] queryEmbedding;
        try
        {
            queryEmbedding = await _embeddingService
                .EmbedAsync(NormalizeEmbeddingSource(query), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.Warning(ex, "Failed to embed recall query");
            return Array.Empty<ConversationRecallResult>();
        }

        var best = await FindMostSimilarAsync(queryEmbedding, Math.Max(1, maxResults), minSimilarity, excludeConversationId, ct)
            .ConfigureAwait(false);
        if (best.Count == 0)
        {
            return Array.Empty<ConversationRecallResult>();
        }

        var bestIds = best.Select(match => match.MessageId).ToList();
        var messages = await _db.Messages
            .AsNoTracking()
            .Where(m => bestIds.Contains(m.Id))
            .Select(m => new
            {
                m.Id,
                m.ConversationId,
                ConversationTitle = m.Conversation.Title,
                m.Role,
                m.Content,
                m.Timestamp,
                m.SortOrder,
                m.EmbeddedAt
            })
            .ToDictionaryAsync(m => m.Id, ct)
            .ConfigureAwait(false);

        // A match whose message was deleted in the meantime is left out.
        return best
            .Where(match => messages.ContainsKey(match.MessageId))
            .Select(match =>
            {
                var message = messages[match.MessageId];
                return new ConversationRecallResult
                {
                    MessageId = message.Id,
                    ConversationId = message.ConversationId,
                    ConversationTitle = string.IsNullOrWhiteSpace(message.ConversationTitle)
                        ? "Untitled conversation"
                        : message.ConversationTitle,
                    Role = message.Role,
                    ContentPreview = BuildPreview(message.Content),
                    Timestamp = message.Timestamp,
                    SortOrder = message.SortOrder,
                    Similarity = match.Similarity,
                    EmbeddedAt = message.EmbeddedAt
                };
            })
            .ToList();
    }

    private readonly record struct Match(long MessageId, float Similarity, DateTime Timestamp);

    /// <summary>
    /// Compares the query with every stored message, one page after the other: only the vectors are
    /// read, and only the best matches are kept.
    /// </summary>
    private async Task<IReadOnlyList<Match>> FindMostSimilarAsync(
        float[] queryEmbedding,
        int maxResults,
        float minSimilarity,
        long? excludeConversationId,
        CancellationToken ct)
    {
        var best = new List<Match>();
        var lastId = 0L;

        while (true)
        {
            var page = await _db.Messages
                .AsNoTracking()
                .Where(m => m.Id > lastId
                            && m.Embedding != null
                            && (m.Role == "user" || m.Role == "assistant")
                            && (!excludeConversationId.HasValue || m.ConversationId != excludeConversationId.Value))
                .OrderBy(m => m.Id)
                .Take(SearchPageSize)
                .Select(m => new { m.Id, m.Timestamp, m.Embedding })
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (var candidate in page)
            {
                // A message embedded by another embedding model (a different vector size) cannot be
                // compared with this query and is skipped rather than failing the whole recall.
                if (!TryParseEmbedding(candidate.Embedding!, out var embedding)
                    || embedding.Length != queryEmbedding.Length)
                {
                    continue;
                }

                var similarity = VectorMath.CosineSimilarity(queryEmbedding, embedding);
                if (similarity >= minSimilarity)
                {
                    best.Add(new Match(candidate.Id, similarity, candidate.Timestamp));
                }
            }

            best = best
                .OrderByDescending(match => match.Similarity)
                .ThenByDescending(match => match.Timestamp)
                .Take(maxResults)
                .ToList();

            if (page.Count < SearchPageSize)
            {
                return best;
            }

            lastId = page[^1].Id;
        }
    }

    private static bool IsEligibleForRecall(MessageEntity message)
    {
        return (message.Role == "user" || message.Role == "assistant")
            && !string.IsNullOrWhiteSpace(message.Content);
    }

    private static string NormalizeEmbeddingSource(string content)
    {
        var normalized = string.Join(" ", content
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        return normalized.Length <= MaxEmbeddingSourceChars
            ? normalized
            : normalized[..MaxEmbeddingSourceChars];
    }

    private static string BuildPreview(string content) => Excerpt.Cut(Excerpt.Plain(content), MaxPreviewChars);

    private static string SerializeEmbedding(IReadOnlyList<float> embedding)
    {
        return string.Join(",", embedding.Select(value => value.ToString("F6", CultureInfo.InvariantCulture)));
    }

    private static bool TryParseEmbedding(string embeddingStr, out float[] embedding)
    {
        embedding = Array.Empty<float>();
        if (string.IsNullOrWhiteSpace(embeddingStr))
        {
            return false;
        }

        var parts = embeddingStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var values = new float[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
            {
                embedding = Array.Empty<float>();
                return false;
            }
        }

        embedding = values;
        return true;
    }
}
