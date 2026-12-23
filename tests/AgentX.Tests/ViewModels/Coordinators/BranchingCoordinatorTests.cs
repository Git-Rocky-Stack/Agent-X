using AgentX.App.ViewModels.Coordinators;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Chat;
using AgentX.Core.Services.Chat.Models;
using AgentX.Core.Services.Localization;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels.Coordinators;

public class BranchingCoordinatorTests
{
    private readonly Mock<IConversationBranchService> _branchService;
    private readonly Mock<IConversationService> _conversationService;
    private readonly BranchingCoordinator _coordinator;

    public BranchingCoordinatorTests()
    {
        _branchService = new Mock<IConversationBranchService>();
        _conversationService = new Mock<IConversationService>();
        _coordinator = CreateCoordinator(ReswLocalization.For());
    }

    private BranchingCoordinator CreateCoordinator(ILocalizationService localization) =>
        new(_branchService.Object, _conversationService.Object, localization);

    // -- BranchFromMessageAsync --------------------------------------

    [Fact]
    public async Task BranchFromMessageAsync_ReturnsResult_OnSuccess()
    {
        // Arrange
        var branchEntity = new ConversationEntity
        {
            Id = 100,
            Title = "Branch from msg 5",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _branchService
            .Setup(s => s.BranchAtMessageAsync(10, 5, "label", default))
            .ReturnsAsync(branchEntity);

        // Act
        var result = await _coordinator.BranchFromMessageAsync(10, 5, "label");

        // Assert
        result.Should().NotBeNull();
        result!.BranchConversationId.Should().Be(100);
        result.Title.Should().Be("Branch from msg 5");
    }

    [Fact]
    public async Task BranchFromMessageAsync_ReturnsNull_OnFailure()
    {
        // Arrange
        _branchService
            .Setup(s => s.BranchAtMessageAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB error"));

        // Act
        var result = await _coordinator.BranchFromMessageAsync(10, 5, null);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public async Task BranchFromMessageAsync_RaisesNotification_OnFailure()
    {
        // Arrange
        NotificationRequestEventArgs? notification = null;
        _coordinator.NotificationRequested += (s, e) => notification = e;

        _branchService
            .Setup(s => s.BranchAtMessageAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB error"));

        // Act
        await _coordinator.BranchFromMessageAsync(10, 5, null);

        // Assert
        notification.Should().NotBeNull();
        notification!.Level.Should().Be("error");
        notification.Title.Should().Be("Branch not created");
    }

    // -- LoadBranchTreeAsync -----------------------------------------

    [Fact]
    public async Task LoadBranchTreeAsync_ReturnsTree_OnSuccess()
    {
        // Arrange
        var tree = new ConversationBranchTree
        {
            Conversation = new ConversationEntity { Id = 10, Title = "Root" },
            Children = new List<ConversationBranchTree>
            {
                new()
                {
                    Conversation = new ConversationEntity { Id = 20, Title = "Branch 1" },
                    BranchPointMessageId = 5
                }
            }
        };
        _branchService
            .Setup(s => s.GetBranchTreeAsync(10, default))
            .ReturnsAsync(tree);

        // Act
        var result = await _coordinator.LoadBranchTreeAsync(10);

        // Assert
        result.Should().NotBeNull();
        result!.Children.Should().HaveCount(1);
        result.Children[0].BranchPointMessageId.Should().Be(5);
    }

    [Fact]
    public async Task LoadBranchTreeAsync_ReturnsNull_OnFailure()
    {
        // Arrange
        _branchService
            .Setup(s => s.GetBranchTreeAsync(It.IsAny<long>(), default))
            .ThrowsAsync(new Exception("DB error"));

        // Act
        var result = await _coordinator.LoadBranchTreeAsync(10);

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public async Task LoadBranchTreeAsync_RaisesNotification_OnFailure()
    {
        // Arrange
        NotificationRequestEventArgs? notification = null;
        _coordinator.NotificationRequested += (s, e) => notification = e;

        _branchService
            .Setup(s => s.GetBranchTreeAsync(It.IsAny<long>(), default))
            .ThrowsAsync(new Exception("DB error"));

        // Act
        await _coordinator.LoadBranchTreeAsync(10);

        // Assert
        notification.Should().NotBeNull();
        notification!.Title.Should().Be("Branches not loaded");
    }

    // -- MergeToMainAsync --------------------------------------------

    [Fact]
    public async Task MergeToMainAsync_CallsService_WithProvidedMessageIds()
    {
        // Arrange
        var request = new MergeBranchRequest(20, 10, new List<long> { 1, 2, 3 });

        // Act
        await _coordinator.MergeToMainAsync(request);

        // Assert
        _branchService.Verify(
            s => s.MergeMessagesAsync(20, It.Is<IReadOnlyList<long>>(ids => ids.Count == 3), 10, default),
            Times.Once);
    }

    [Fact]
    public async Task MergeToMainAsync_AddsOnlyWhatTheBranchSaysBeyondTheConversation()
    {
        // The branch is a copy of the conversation up to message 2; merging the copy as well
        // would repeat the conversation at its own end.
        HasMessages(10, (1, "user", "Question"), (2, "assistant", "Answer"), (3, "user", "Main goes on"));
        HasMessages(20, (100, "user", "Question"), (101, "assistant", "Answer"),
            (102, "user", "The branch goes on"), (103, "assistant", "Its answer"));

        await _coordinator.MergeToMainAsync(new MergeBranchRequest(20, 10, null));

        _branchService.Verify(
            s => s.MergeMessagesAsync(20, It.Is<IReadOnlyList<long>>(ids => ids.SequenceEqual(new long[] { 102, 103 })), 10, default),
            Times.Once);
    }

    [Fact]
    public async Task MergeToMainAsync_SaysSo_WhenTheBranchHasNothingOfItsOwn()
    {
        HasMessages(10, (1, "user", "Question"), (2, "assistant", "Answer"));
        HasMessages(20, (100, "user", "Question"), (101, "assistant", "Answer"));
        NotificationRequestEventArgs? notification = null;
        _coordinator.NotificationRequested += (_, e) => notification = e;

        await _coordinator.MergeToMainAsync(new MergeBranchRequest(20, 10, null));

        notification!.Title.Should().Be("Nothing to merge");
        _branchService.Verify(
            s => s.MergeMessagesAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<long>(), default),
            Times.Never);
    }

    private void HasMessages(long conversationId, params (long Id, string Role, string Content)[] messages) =>
        _conversationService
            .Setup(s => s.GetMessagesAsync(conversationId))
            .ReturnsAsync(messages
                .Select(m => new MessageEntity { Id = m.Id, Role = m.Role, Content = m.Content })
                .ToList());

    [Fact]
    public async Task MergeToMainAsync_RaisesNotification_OnSuccess()
    {
        // Arrange
        NotificationRequestEventArgs? notification = null;
        _coordinator.NotificationRequested += (s, e) => notification = e;

        var request = new MergeBranchRequest(20, 10, new List<long> { 1 });

        // Act
        await _coordinator.MergeToMainAsync(request);

        // Assert
        notification.Should().NotBeNull();
        notification!.Level.Should().Be("info");
        notification.Title.Should().Be("Branch merged");
    }

    [Fact]
    public async Task MergeToMainAsync_RaisesNotification_OnFailure()
    {
        // Arrange
        NotificationRequestEventArgs? notification = null;
        _coordinator.NotificationRequested += (s, e) => notification = e;

        _branchService
            .Setup(s => s.MergeMessagesAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<long>(), default))
            .ThrowsAsync(new Exception("Merge error"));

        var request = new MergeBranchRequest(20, 10, new List<long> { 1 });

        // Act
        await _coordinator.MergeToMainAsync(request);

        // Assert
        notification.Should().NotBeNull();
        notification!.Level.Should().Be("error");
        notification.Title.Should().Be("Branch not merged");
    }

    [Fact]
    public async Task MergeToMainAsync_DoesNothing_WhenRequestIsNull()
    {
        // Act
        await _coordinator.MergeToMainAsync(null!);

        // Assert
        _branchService.Verify(
            s => s.MergeMessagesAsync(It.IsAny<long>(), It.IsAny<IReadOnlyList<long>>(), It.IsAny<long>(), default),
            Times.Never);
    }

    // -- DeleteBranchAsync -------------------------------------------

    [Fact]
    public async Task DeleteBranchAsync_CallsService()
    {
        // Act
        var deleted = await _coordinator.DeleteBranchAsync(42);

        // Assert
        deleted.Should().BeTrue();
        _branchService.Verify(s => s.DeleteBranchAsync(42, true, default), Times.Once);
    }

    [Fact]
    public async Task DeleteBranchAsync_RaisesNotification_OnSuccess()
    {
        // Arrange
        NotificationRequestEventArgs? notification = null;
        _coordinator.NotificationRequested += (s, e) => notification = e;

        // Act
        await _coordinator.DeleteBranchAsync(42);

        // Assert
        notification.Should().NotBeNull();
        notification!.Level.Should().Be("info");
        notification.Title.Should().Be("Branch deleted");
    }

    [Fact]
    public async Task DeleteBranchAsync_RaisesNotification_OnFailure()
    {
        // Arrange
        NotificationRequestEventArgs? notification = null;
        _coordinator.NotificationRequested += (s, e) => notification = e;

        _branchService
            .Setup(s => s.DeleteBranchAsync(It.IsAny<long>(), It.IsAny<bool>(), default))
            .ThrowsAsync(new Exception("Delete error"));

        // Act
        await _coordinator.DeleteBranchAsync(42);

        // Assert
        notification.Should().NotBeNull();
        notification!.Level.Should().Be("error");
        notification.Title.Should().Be("Branch not deleted");
    }

    // --- Localization ---

    [Fact]
    public async Task LoadBranchTreeAsync_OnFailure_SaysSoInTheUsersLanguage()
    {
        var coordinator = CreateCoordinator(ReswLocalization.For("de"));
        NotificationRequestEventArgs? notification = null;
        coordinator.NotificationRequested += (_, e) => notification = e;
        _branchService
            .Setup(s => s.GetBranchTreeAsync(It.IsAny<long>(), default))
            .ThrowsAsync(new Exception("DB error"));

        await coordinator.LoadBranchTreeAsync(10);

        notification!.Title.Should().Be("Zweige nicht geladen");
        notification.Message.Should().Be(
            "Die Zweige dieser Unterhaltung konnten nicht gelesen werden; der Grund steht im Protokoll.",
            "the reason is for the log, not for the reader");
    }

    [Fact]
    public async Task MergeToMainAsync_OnSuccess_SaysSoInTheUsersLanguage()
    {
        var coordinator = CreateCoordinator(ReswLocalization.For("fr"));
        NotificationRequestEventArgs? notification = null;
        coordinator.NotificationRequested += (_, e) => notification = e;

        await coordinator.MergeToMainAsync(new MergeBranchRequest(20, 10, new List<long> { 1 }));

        notification!.Title.Should().Be("Branche fusionnée");
        notification.Message.Should().Be(
            "Ses messages se trouvent maintenant à la fin de la conversation principale.");
    }

    [Fact]
    public async Task DeleteBranchAsync_SaysSoInTheUsersLanguage()
    {
        var coordinator = CreateCoordinator(ReswLocalization.For("ja"));
        NotificationRequestEventArgs? notification = null;
        coordinator.NotificationRequested += (_, e) => notification = e;

        await coordinator.DeleteBranchAsync(42);

        notification!.Title.Should().Be("ブランチを削除しました");
        notification.Message.Should().Be("このブランチは削除されました。");
    }

    [Fact]
    public async Task BranchFromMessageAsync_OnFailure_TitlesTheNoticeInTheUsersLanguage()
    {
        var coordinator = CreateCoordinator(ReswLocalization.For("es"));
        NotificationRequestEventArgs? notification = null;
        coordinator.NotificationRequested += (_, e) => notification = e;
        _branchService
            .Setup(s => s.BranchAtMessageAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB error"));

        await coordinator.BranchFromMessageAsync(10, 5, null);

        notification!.Title.Should().Be("Rama no creada");
        notification.Message.Should().StartWith("No se pudo crear una rama aquí.").And.NotContain("DB error");
    }
}
