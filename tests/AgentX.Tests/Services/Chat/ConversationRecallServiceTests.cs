using AgentX.Core.AI;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Chat;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Serilog;
using Xunit;

namespace AgentX.Tests.Services.Chat;

public sealed class ConversationRecallServiceTests : IDisposable
{
    private readonly TestDbContextFactory _dbFactory = new();
    private readonly Mock<IEmbeddingService> _embeddingService = new();
    private readonly ILogger _logger = Log.ForContext<ConversationRecallServiceTests>();

    public ConversationRecallServiceTests()
    {
        _embeddingService.SetupGet(service => service.ModelName).Returns("all-minilm");
    }

    public void Dispose()
    {
        _dbFactory.Dispose();
    }

    [Fact]
    public async Task RefreshRecentConversationEmbeddingsAsync_persists_embeddings_for_recall_eligible_messages()
    {
        using var db = _dbFactory.CreateContext();
        var conversation = await SeedConversationAsync(db, "Recall seed");
        await SeedMessageAsync(db, conversation.Id, 0, "user", "Dashboard analytics planning");
        await SeedMessageAsync(db, conversation.Id, 1, "assistant", "We should surface recall health.");
        await SeedMessageAsync(db, conversation.Id, 2, "system", "System note");

        _embeddingService
            .Setup(service => service.EmbedBatchAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                [1f, 0f, 0f],
                [0f, 1f, 0f]
            ]);

        await using var sut = new ConversationRecallService(db, _embeddingService.Object, _logger);

        var refreshed = await sut.RefreshRecentConversationEmbeddingsAsync();

        refreshed.Should().Be(2);

        var messages = await db.Messages
            .AsNoTracking()
            .OrderBy(message => message.SortOrder)
            .ToListAsync();

        messages[0].Embedding.Should().NotBeNullOrWhiteSpace();
        messages[0].EmbeddingModel.Should().Be("all-minilm");
        messages[0].EmbeddingDimensions.Should().Be(3);
        messages[0].EmbeddedAt.Should().NotBeNull();
        messages[1].Embedding.Should().NotBeNullOrWhiteSpace();
        messages[2].Embedding.Should().BeNull();
    }

    [Fact]
    public async Task Saving_a_message_does_not_wait_for_the_embedding_model()
    {
        using var db = _dbFactory.CreateContext();
        var conversation = await SeedConversationAsync(db, "Slow model");
        var model = new TaskCompletionSource<float[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _embeddingService
            .Setup(service => service.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(model.Task);
        await using var sut = new ConversationRecallService(db, _embeddingService.Object, _logger);
        var conversations = new ConversationService(db, _logger, sut);

        await conversations.AddMessageAsync(conversation.Id, "user", "Hello").WaitAsync(TimeSpan.FromSeconds(20));

        (await EmbeddedContentsAsync(db)).Should().BeEmpty();
        model.SetResult([1f, 0f, 0f]);
        await WaitUntilEmbeddedAsync(db, "Hello");
    }

    [Fact]
    public async Task Messages_are_embedded_one_after_the_other_in_the_order_they_were_saved()
    {
        using var db = _dbFactory.CreateContext();
        var conversation = await SeedConversationAsync(db, "Order");
        var embedded = new List<string>();
        _embeddingService
            .Setup(service => service.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async (string text, CancellationToken ct) =>
            {
                embedded.Add($"{text} begins");
                await Task.Delay(5, ct);
                embedded.Add($"{text} ends");
                return [1f, 0f, 0f];
            });
        await using var sut = new ConversationRecallService(db, _embeddingService.Object, _logger);
        var conversations = new ConversationService(db, _logger, sut);

        foreach (var text in new[] { "one", "two", "three" })
        {
            await conversations.AddMessageAsync(conversation.Id, "user", text);
        }

        await WaitUntilEmbeddedAsync(db, "one", "two", "three");
        embedded.Should().Equal("one begins", "one ends", "two begins", "two ends", "three begins", "three ends");
    }

    [Fact]
    public async Task A_message_the_model_did_not_embed_is_embedded_once_it_answers()
    {
        using var db = _dbFactory.CreateContext();
        var conversation = await SeedConversationAsync(db, "Model was off");
        await SeedMessageAsync(db, conversation.Id, 0, "user", "From an earlier session");
        _embeddingService
            .SetupSequence(service => service.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("connection refused"))
            .ReturnsAsync([1f, 0f, 0f])
            .ReturnsAsync([0f, 1f, 0f])
            .ReturnsAsync([0f, 0f, 1f]);
        await using var sut = new ConversationRecallService(db, _embeddingService.Object, _logger);
        var conversations = new ConversationService(db, _logger, sut);

        await conversations.AddMessageAsync(conversation.Id, "user", "While the model was off");
        await conversations.AddMessageAsync(conversation.Id, "user", "After it came back");

        await WaitUntilEmbeddedAsync(db, "From an earlier session", "While the model was off", "After it came back");
    }

    [Fact]
    public async Task Closing_the_app_stops_the_work_and_the_next_session_picks_it_up()
    {
        using var db = _dbFactory.CreateContext();
        var conversation = await SeedConversationAsync(db, "Closing");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _embeddingService
            .Setup(service => service.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return [];
            });
        var closing = new ConversationRecallService(db, _embeddingService.Object, _logger);
        await new ConversationService(db, _logger, closing).AddMessageAsync(conversation.Id, "user", "Unfinished");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(20));

        await closing.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20));

        (await EmbeddedContentsAsync(db)).Should().BeEmpty();
        _embeddingService
            .Setup(service => service.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([1f, 0f, 0f]);
        await using var next = new ConversationRecallService(db, _embeddingService.Object, _logger);
        await new ConversationService(db, _logger, next).AddMessageAsync(conversation.Id, "user", "Next session");
        await WaitUntilEmbeddedAsync(db, "Unfinished", "Next session");
    }

    [Fact]
    public async Task SearchRelevantMessagesAsync_finds_the_best_matches_among_many_messages()
    {
        using var db = _dbFactory.CreateContext();
        var conversation = await SeedConversationAsync(db, "Long history");
        for (var i = 0; i < 1200; i++)
        {
            db.Messages.Add(new MessageEntity
            {
                ConversationId = conversation.Id,
                Role = "user",
                Content = $"message {i}",
                SortOrder = i,
                Timestamp = new DateTime(2026, 4, 23, 8, 0, 0, DateTimeKind.Utc).AddSeconds(i),
                Embedding = i switch { 3 => "1.0,0.1", 700 => "1.0,0.0", 1199 => "1.0,0.2", _ => "0.0,1.0" }
            });
        }

        await db.SaveChangesAsync();
        _embeddingService
            .Setup(service => service.EmbedAsync("query", It.IsAny<CancellationToken>()))
            .ReturnsAsync([1f, 0f]);
        await using var sut = new ConversationRecallService(db, _embeddingService.Object, _logger);

        var results = await sut.SearchRelevantMessagesAsync("query", maxResults: 2, minSimilarity: 0.5f);

        results.Select(result => result.ContentPreview).Should().Equal("message 700", "message 3");
    }

    [Fact]
    public async Task SearchRelevantMessagesAsync_returns_similarity_ranked_cross_conversation_results()
    {
        using var db = _dbFactory.CreateContext();

        var analytics = await SeedConversationAsync(db, "Analytics roadmap");
        var sync = await SeedConversationAsync(db, "Sync cleanup");

        await SeedMessageAsync(
            db,
            analytics.Id,
            0,
            "assistant",
            "The dashboard should surface analytics and recall health together.",
            embedding: "1.000000,0.000000,0.000000");
        await SeedMessageAsync(
            db,
            sync.Id,
            0,
            "assistant",
            "Sync scope needs a better collection picker.",
            embedding: "0.100000,0.950000,0.000000");

        _embeddingService
            .Setup(service => service.EmbedAsync("dashboard analytics recall", It.IsAny<CancellationToken>()))
            .ReturnsAsync([1f, 0f, 0f]);

        await using var sut = new ConversationRecallService(db, _embeddingService.Object, _logger);

        var results = await sut.SearchRelevantMessagesAsync(
            "dashboard analytics recall",
            maxResults: 4,
            minSimilarity: 0.6f);

        results.Should().ContainSingle();
        results[0].ConversationTitle.Should().Be("Analytics roadmap");
        results[0].Role.Should().Be("assistant");
        results[0].Similarity.Should().BeGreaterThan(0.9f);
        results[0].ContentPreview.Should().Contain("dashboard");
    }

    [Fact]
    public async Task SearchRelevantMessagesAsync_skips_messages_embedded_by_another_model()
    {
        // After a switch to an embedding model with a different vector size, older message
        // vectors cannot be compared with the query. They are skipped; the comparison used to
        // throw and fail the whole recall.
        using var db = _dbFactory.CreateContext();
        var conversation = await SeedConversationAsync(db, "Mixed models");
        await SeedMessageAsync(db, conversation.Id, 0, "assistant", "Embedded by the old four-dimension model.",
            embedding: "1.000000,0.000000,0.000000,0.000000");
        await SeedMessageAsync(db, conversation.Id, 1, "assistant", "Embedded by the current model.",
            embedding: "1.000000,0.000000,0.000000");

        _embeddingService
            .Setup(service => service.EmbedAsync("current model", It.IsAny<CancellationToken>()))
            .ReturnsAsync([1f, 0f, 0f]);

        await using var sut = new ConversationRecallService(db, _embeddingService.Object, _logger);

        var results = await sut.SearchRelevantMessagesAsync("current model", maxResults: 4, minSimilarity: 0.5f);

        results.Should().ContainSingle().Which.ContentPreview.Should().Contain("current model");
    }

    private static async Task<List<string>> EmbeddedContentsAsync(AgentX.Core.Data.AgentXDbContext db) =>
        await db.Messages.AsNoTracking().Where(message => message.Embedding != null)
            .Select(message => message.Content).ToListAsync();

    private static async Task WaitUntilEmbeddedAsync(AgentX.Core.Data.AgentXDbContext db, params string[] contents)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && (await EmbeddedContentsAsync(db)).Count < contents.Length)
        {
            await Task.Delay(20);
        }

        (await EmbeddedContentsAsync(db)).Should().BeEquivalentTo(contents);
    }

    private static async Task<ConversationEntity> SeedConversationAsync(
        AgentX.Core.Data.AgentXDbContext db,
        string title)
    {
        var conversation = new ConversationEntity
        {
            Title = title,
            ModelId = "llama3.1:8b",
            CreatedAt = new DateTime(2026, 4, 23, 8, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2026, 4, 23, 8, 0, 0, DateTimeKind.Utc),
            MessageCount = 0,
            TokensUsed = 0
        };

        db.Conversations.Add(conversation);
        await db.SaveChangesAsync();
        return conversation;
    }

    private static async Task SeedMessageAsync(
        AgentX.Core.Data.AgentXDbContext db,
        long conversationId,
        int sortOrder,
        string role,
        string content,
        string? embedding = null)
    {
        db.Messages.Add(new MessageEntity
        {
            ConversationId = conversationId,
            Role = role,
            Content = content,
            SortOrder = sortOrder,
            Timestamp = new DateTime(2026, 4, 23, 8, sortOrder + 1, 0, DateTimeKind.Utc),
            TokenCount = 24,
            Embedding = embedding,
            EmbeddingModel = embedding is null ? null : "all-minilm",
            EmbeddedAt = embedding is null ? null : new DateTime(2026, 4, 23, 8, sortOrder + 2, 0, DateTimeKind.Utc)
        });

        var conversation = await db.Conversations.SingleAsync(item => item.Id == conversationId);
        conversation.MessageCount += 1;
        conversation.UpdatedAt = new DateTime(2026, 4, 23, 8, sortOrder + 3, 0, DateTimeKind.Utc);
        await db.SaveChangesAsync();
    }
}
