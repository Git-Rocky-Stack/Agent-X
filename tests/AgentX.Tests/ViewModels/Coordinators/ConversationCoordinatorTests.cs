using AgentX.App.ViewModels.Coordinators;
using AgentX.Core.Data.Entities;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Feedback;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels.Coordinators;

public class ConversationCoordinatorTests
{
    private readonly Mock<IConversationService> _conversationService;
    private readonly Mock<IFeedbackService> _feedbackService;
    private readonly ConversationCoordinator _coordinator;

    public ConversationCoordinatorTests()
    {
        _conversationService = new Mock<IConversationService>();
        _feedbackService = new Mock<IFeedbackService>();
        _coordinator = new ConversationCoordinator(
            _conversationService.Object,
            _feedbackService.Object);
    }

    [Fact]
    public async Task ReadingConversationsAndMessages_LeavesTheUiThreadFree()
    {
        using var ui = new SingleThreadSynchronizationContext();
        var readOn = new List<int>();
        void Note() => readOn.Add(Environment.CurrentManagedThreadId);
        _conversationService.Setup(s => s.GetAllConversationsAsync(false)).Callback(Note).ReturnsAsync([]);
        _conversationService.Setup(s => s.SearchConversationsAsync("fox")).Callback(Note).ReturnsAsync([]);
        _conversationService.Setup(s => s.GetMessagesAsync(1)).Callback(Note)
            .ReturnsAsync([new MessageEntity { Id = 5, ConversationId = 1, Role = "assistant", Content = "Hello" }]);
        _feedbackService.Setup(s => s.GetFeedbackForMessageAsync(5, It.IsAny<CancellationToken>())).Callback(Note)
            .ReturnsAsync((FeedbackEntity?)null);

        await ui.RunAsync(async () =>
        {
            await _coordinator.LoadConversationsAsync();
            await _coordinator.LoadConversationsAsync("fox");
            await _coordinator.LoadMessagesAsync(1);
        });

        readOn.Should().HaveCount(4).And.NotContain(ui.ThreadId, "SQLite answers on the thread that asks");
    }

    // -- LoadConversationsAsync -------------------------------------

    [Fact]
    public async Task LoadConversationsAsync_ReturnsSummaries()
    {
        // Arrange
        var conversations = new List<ConversationEntity>
        {
            new()
            {
                Id = 1,
                Title = "Conv 1",
                UpdatedAt = DateTime.UtcNow,
                IsPinned = true,
                MessageCount = 5,
                FolderName = "Work"
            },
            new()
            {
                Id = 2,
                Title = "Conv 2",
                UpdatedAt = DateTime.UtcNow,
                IsPinned = false,
                MessageCount = 0,
                FolderName = null
            }
        };
        _conversationService
            .Setup(s => s.GetAllConversationsAsync(false))
            .ReturnsAsync(conversations);

        // Act
        var result = await _coordinator.LoadConversationsAsync();

        // Assert
        result.Should().HaveCount(2);
        result![0].Id.Should().Be(1);
        result[0].IsPinned.Should().BeTrue();
        result[0].FolderName.Should().Be("Work");
        result[1].Id.Should().Be(2);
    }

    [Fact]
    public async Task LoadConversationsAsync_SearchesWhenThereIsSomethingToFind()
    {
        _conversationService
            .Setup(s => s.SearchConversationsAsync("weld"))
            .ReturnsAsync([new ConversationEntity { Id = 10, Title = "Weld seam" }]);

        var result = await _coordinator.LoadConversationsAsync(" weld ");

        result.Should().ContainSingle().Which.Title.Should().Be("Weld seam");
    }

    [Fact]
    public async Task WhatCannotBeRead_IsNotReportedAsEmpty()
    {
        _conversationService.Setup(s => s.GetAllConversationsAsync(false)).ThrowsAsync(new Exception("DB error"));
        _conversationService.Setup(s => s.GetMessagesAsync(1)).ThrowsAsync(new Exception("DB error"));

        (await _coordinator.LoadConversationsAsync()).Should().BeNull();
        (await _coordinator.LoadMessagesAsync(1)).Should().BeNull();
    }

    // -- Changes ----------------------------------------------------

    public static TheoryData<string> Changes => ["pin", "folder", "prompt", "delete"];

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AChange_SaysWhetherItWasMade(string change)
    {
        (await MakeAsync(change)).Should().BeTrue();
        _conversationService.Invocations.Should().ContainSingle();

        _conversationService.Setup(s => s.TogglePinAsync(5)).ThrowsAsync(new Exception("DB error"));
        _conversationService.Setup(s => s.SetConversationFolderAsync(5, "Research")).ThrowsAsync(new Exception("DB error"));
        _conversationService.Setup(s => s.SetSystemPromptAsync(5, "Be brief.")).ThrowsAsync(new Exception("DB error"));
        _conversationService.Setup(s => s.DeleteConversationAsync(5)).ThrowsAsync(new Exception("DB error"));

        (await MakeAsync(change)).Should().BeFalse();
    }

    private Task<bool> MakeAsync(string change) => change switch
    {
        "pin" => _coordinator.TogglePinAsync(5),
        "folder" => _coordinator.SetConversationFolderAsync(5, "Research"),
        "prompt" => _coordinator.SetSystemPromptAsync(5, "Be brief."),
        _ => _coordinator.DeleteConversationAsync(5)
    };

    // -- LoadFolderNamesAsync ---------------------------------------

    [Fact]
    public async Task LoadFolderNamesAsync_ReturnsNames()
    {
        // Arrange
        var folders = new List<string> { "Work", "Personal", "Research" };
        _conversationService
            .Setup(s => s.GetAllFolderNamesAsync())
            .ReturnsAsync(folders);

        // Act
        var result = await _coordinator.LoadFolderNamesAsync();

        // Assert
        result.Should().HaveCount(3);
        result.Should().Contain("Work");
    }

    [Fact]
    public async Task LoadFolderNamesAsync_ReturnsEmpty_OnFailure()
    {
        // Arrange
        _conversationService
            .Setup(s => s.GetAllFolderNamesAsync())
            .ThrowsAsync(new Exception("DB error"));

        // Act
        var result = await _coordinator.LoadFolderNamesAsync();

        // Assert
        result.Should().BeEmpty();
    }

    // -- LoadMessagesAsync ------------------------------------------

    [Fact]
    public async Task LoadMessagesAsync_ReturnsMessageSummaries()
    {
        // Arrange
        var messages = new List<MessageEntity>
        {
            new()
            {
                Id = 100,
                ConversationId = 1,
                SortOrder = 0,
                Role = "user",
                Content = "Hello",
                Timestamp = DateTime.UtcNow,
                TokenCount = 0,
                GenerationTimeMs = null
            },
            new()
            {
                Id = 101,
                ConversationId = 1,
                SortOrder = 1,
                Role = "assistant",
                Content = "Hi there!",
                Timestamp = DateTime.UtcNow,
                TokenCount = 5,
                GenerationTimeMs = 200
            }
        };
        _conversationService
            .Setup(s => s.GetMessagesAsync(1))
            .ReturnsAsync(messages);

        // Act
        var result = await _coordinator.LoadMessagesAsync(1);

        // Assert
        result.Should().HaveCount(2);
        result![0].Role.Should().Be("user");
        result[0].MessageId.Should().Be(100);
        result[1].Role.Should().Be("assistant");
        result[1].MessageId.Should().Be(101);
        result[1].TokenCount.Should().Be(5);
    }

    [Fact]
    public async Task LoadMessagesAsync_BringsBackTheWebSourcesSavedWithAnAnswer()
    {
        var sources = MessageCitations.Serialize(
            [new WebCitation { Title = "Release notes", Url = "https://example.org/notes", Source = WebCitationSource.Web }]);
        _conversationService
            .Setup(s => s.GetMessagesAsync(1))
            .ReturnsAsync(new List<MessageEntity>
            {
                new() { Id = 100, ConversationId = 1, SortOrder = 0, Role = "user", Content = "What changed?" },
                new() { Id = 101, ConversationId = 1, SortOrder = 1, Role = "assistant", Content = "Version 2 [1].", CitationsJson = sources },
                new() { Id = 102, ConversationId = 1, SortOrder = 2, Role = "assistant", Content = "Older", CitationsJson = "not json" }
            });

        var result = await _coordinator.LoadMessagesAsync(1);

        result![0].WebCitations.Should().BeEmpty();
        result[1].WebCitations.Should().ContainSingle().Which.Url.Should().Be("https://example.org/notes");
        result[2].WebCitations.Should().BeEmpty();
    }

    [Fact]
    public async Task LoadMessagesAsync_LoadsFeedbackForAssistantMessages()
    {
        // Arrange
        var messages = new List<MessageEntity>
        {
            new()
            {
                Id = 200,
                ConversationId = 1,
                SortOrder = 0,
                Role = "assistant",
                Content = "Response",
                Timestamp = DateTime.UtcNow,
                TokenCount = 0
            }
        };
        _conversationService
            .Setup(s => s.GetMessagesAsync(1))
            .ReturnsAsync(messages);

        var feedback = new FeedbackEntity
        {
            Id = 1,
            MessageId = 200,
            Rating = "positive"
        };
        _feedbackService
            .Setup(s => s.GetFeedbackForMessageAsync(200, It.IsAny<CancellationToken>()))
            .ReturnsAsync(feedback);

        // Act
        var result = await _coordinator.LoadMessagesAsync(1);

        // Assert
        result.Should().HaveCount(1);
        result![0].FeedbackRating.Should().Be("positive");
    }
}
