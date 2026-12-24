using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Inbox;
using AgentX.Core.Services.Localization;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class InboxViewModelTests
{
    private readonly Mock<IInboxService> _inboxService = new();
    private readonly Mock<ICollectionService> _collectionService = new();
    private readonly Mock<IOperationsDrillInService> _operationsDrillInService = new();

    public InboxViewModelTests() =>
        _inboxService.Setup(service => service.GetStatusCountsAsync()).ReturnsAsync(Pending(0));

    private static Dictionary<string, int> Pending(int count) => new() { ["pending"] = count };

    [Fact]
    public async Task Each_status_says_how_many_items_it_stands_for()
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync()).ReturnsAsync(Array.Empty<CollectionEntity>());
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        _inboxService.Setup(service => service.GetStatusCountsAsync())
            .ReturnsAsync(new Dictionary<string, int> { ["pending"] = 2, ["accepted"] = 1200 });
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);

        viewModel.StatusFilters.Should().OnlyContain(status => status.Count == null, "nothing was counted yet");
        await viewModel.InitializeAsync();

        viewModel.StatusFilters.Select(status => (status.Value, status.Count))
            .Should().Equal(("pending", 2), ("accepted", 1200), ("rejected", 0), ("deferred", 0), ("all", 1202));
        viewModel.PendingCount.Should().Be(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Decided_items_are_deleted_only_after_the_user_agrees(bool agrees)
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync()).ReturnsAsync(Array.Empty<CollectionEntity>());
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        _inboxService.Setup(service => service.GetStatusCountsAsync())
            .ReturnsAsync(new Dictionary<string, int> { ["pending"] = 4, ["accepted"] = 2, ["rejected"] = 1 });
        ConfirmationRequest? asked = null;
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object)
        {
            ConfirmDestructiveActionAsync = request =>
            {
                asked = request;
                return Task.FromResult(agrees);
            },
        };

        viewModel.DeleteDecidedCommand.CanExecute(null).Should().BeFalse("nothing was counted yet");
        await viewModel.InitializeAsync();
        await viewModel.DeleteDecidedCommand.ExecuteAsync(null);

        asked!.Message.Should().StartWith("Entries to delete from this list: 3.");
        _inboxService.Verify(service => service.DeleteProcessedItemsAsync(), agrees ? Times.Once() : Times.Never());
        (viewModel.Outcome?.Text).Should().Be(agrees ? "Accepted and rejected items deleted: 3" : null);
    }

    [Fact]
    public async Task InitializeAsync_focuses_requested_operations_item()
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _inboxService.Setup(service => service.GetStatusCountsAsync())
            .ReturnsAsync(Pending(2));
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 1,
                    FileName = "Older note.md",
                    FileType = "Markdown",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30)
                },
                new InboxItemEntity
                {
                    Id = 7,
                    FileName = "Board update.docx",
                    FileType = "Document",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-10)
                }
            ]);
        _operationsDrillInService.Setup(service => service.ConsumePendingInboxRequest())
            .Returns(new OperationsInboxDrillInRequest(7, "Opened inbox item \"Board update.docx\" from Operations"));

        var viewModel = new InboxViewModel(
            _inboxService.Object,
            _collectionService.Object,
            ReswLocalization.For(),
            _operationsDrillInService.Object);

        await viewModel.InitializeAsync();

        viewModel.InboxItems.Should().HaveCount(2);
        viewModel.InboxItems[0].Id.Should().Be(7);
        viewModel.InboxItems[0].IsFocused.Should().BeTrue();
        viewModel.FocusedInboxItemId.Should().Be(7);
        viewModel.FocusedInboxSourceLabel.Should().Contain("Board update.docx");
        viewModel.Outcome.Should().BeNull("the note says it once");
    }

    [Fact]
    public async Task InitializeAsync_widens_filter_for_requested_operations_item_and_sets_visibility_hint()
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _inboxService.Setup(service => service.GetStatusCountsAsync())
            .ReturnsAsync(Pending(1));
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 1,
                    FileName = "Pending note.md",
                    FileType = "Markdown",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30)
                }
            ]);
        _inboxService.Setup(service => service.GetAllItemsAsync(null, 0, int.MaxValue))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 1,
                    FileName = "Pending note.md",
                    FileType = "Markdown",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30)
                },
                new InboxItemEntity
                {
                    Id = 7,
                    FileName = "Board update.docx",
                    FileType = "Document",
                    Status = "accepted",
                    AddedAt = DateTime.UtcNow.AddMinutes(-10)
                }
            ]);
        _operationsDrillInService.Setup(service => service.ConsumePendingInboxRequest())
            .Returns(new OperationsInboxDrillInRequest(7, "Opened inbox item \"Board update.docx\" from Operations"));

        var viewModel = new InboxViewModel(
            _inboxService.Object,
            _collectionService.Object,
            ReswLocalization.For(),
            _operationsDrillInService.Object);

        await viewModel.InitializeAsync();

        viewModel.StatusFilter.Should().Be("all");
        viewModel.InboxItems[0].Id.Should().Be(7);
    }

    [Fact]
    public async Task RefreshCommand_preserves_focused_inbox_landing_until_dismissed()
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _inboxService.Setup(service => service.GetStatusCountsAsync())
            .ReturnsAsync(Pending(2));
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 1,
                    FileName = "Older note.md",
                    FileType = "Markdown",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30)
                },
                new InboxItemEntity
                {
                    Id = 7,
                    FileName = "Board update.docx",
                    FileType = "Document",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-10)
                }
            ]);
        _operationsDrillInService.Setup(service => service.ConsumePendingInboxRequest())
            .Returns(new OperationsInboxDrillInRequest(7, "Opened inbox item \"Board update.docx\" from Operations"));

        var viewModel = new InboxViewModel(
            _inboxService.Object,
            _collectionService.Object,
            ReswLocalization.For(),
            _operationsDrillInService.Object);

        await viewModel.InitializeAsync();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.FocusedInboxSourceLabel.Should().NotBeEmpty();
        viewModel.FocusedInboxItemId.Should().Be(7);
        viewModel.InboxItems[0].Id.Should().Be(7);
        viewModel.InboxItems[0].IsFocused.Should().BeTrue();
    }

    [Fact]
    public async Task DismissFocusedInboxLandingCommand_clears_banner_row_focus_and_status()
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _inboxService.Setup(service => service.GetStatusCountsAsync())
            .ReturnsAsync(Pending(2));
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 1,
                    FileName = "Older note.md",
                    FileType = "Markdown",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30)
                },
                new InboxItemEntity
                {
                    Id = 7,
                    FileName = "Board update.docx",
                    FileType = "Document",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-10)
                }
            ]);
        _operationsDrillInService.Setup(service => service.ConsumePendingInboxRequest())
            .Returns(new OperationsInboxDrillInRequest(7, "Opened inbox item \"Board update.docx\" from Operations"));

        var viewModel = new InboxViewModel(
            _inboxService.Object,
            _collectionService.Object,
            ReswLocalization.For(),
            _operationsDrillInService.Object);

        await viewModel.InitializeAsync();
        viewModel.DismissFocusedInboxLandingCommand.Execute(null);

        viewModel.FocusedInboxItemId.Should().Be(0);
        viewModel.FocusedInboxSourceLabel.Should().BeEmpty();
        viewModel.Outcome.Should().BeNull();
        viewModel.InboxItems.Should().OnlyContain(item => !item.IsFocused);
    }

    [Fact]
    public async Task AcceptItemCommand_resolves_focused_inbox_item_after_successful_accept()
    {
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _inboxService.SetupSequence(service => service.GetStatusCountsAsync())
            .ReturnsAsync(Pending(2))
            .ReturnsAsync(Pending(1));
        _inboxService.SetupSequence(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 1,
                    FileName = "Older note.md",
                    FileType = "Markdown",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30)
                },
                new InboxItemEntity
                {
                    Id = 7,
                    FileName = "Board update.docx",
                    FileType = "Document",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-10)
                }
            ])
            .ReturnsAsync(
            [
                new InboxItemEntity
                {
                    Id = 1,
                    FileName = "Older note.md",
                    FileType = "Markdown",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.AddMinutes(-30)
                }
            ]);
        _inboxService.Setup(service => service.AcceptItemAsync(7, null))
            .ReturnsAsync(new InboxAcceptResult(7, InboxAcceptOutcome.Imported, 99));
        _operationsDrillInService.Setup(service => service.ConsumePendingInboxRequest())
            .Returns(new OperationsInboxDrillInRequest(7, "Opened inbox item \"Board update.docx\" from Operations"));

        var viewModel = new InboxViewModel(
            _inboxService.Object,
            _collectionService.Object,
            ReswLocalization.For(),
            _operationsDrillInService.Object);

        await viewModel.InitializeAsync();
        await viewModel.AcceptItemCommand.ExecuteAsync(7L);

        _inboxService.Verify(service => service.AcceptItemAsync(7, null), Times.Once);
        viewModel.FocusedInboxItemId.Should().Be(0);
        viewModel.FocusedInboxSourceLabel.Should().BeEmpty();
        viewModel.InboxItems.Should().OnlyContain(item => !item.IsFocused);
        viewModel.Outcome.Should().Be(Outcome.Done(
            "Accepted: Board update.docx", "It is in the Knowledge Vault and is being indexed."));
    }

    [Fact]
    public async Task AcceptItemCommand_when_content_is_already_in_the_vault_says_it_was_linked()
    {
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        _inboxService.Setup(service => service.AcceptItemAsync(3, null))
            .ReturnsAsync(new InboxAcceptResult(3, InboxAcceptOutcome.AlreadyInVault, 12));
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);

        await viewModel.AcceptItemCommand.ExecuteAsync(3L);

        viewModel.Outcome!.IsDone.Should().BeTrue();
        viewModel.Outcome.Detail.Should().Contain("was already in the Knowledge Vault").And.NotContain("being indexed");
    }

    [Fact]
    public async Task AcceptItemCommand_when_the_file_is_gone_says_what_to_do()
    {
        var viewModel = await CreateWithClipAsync();
        _inboxService.Setup(service => service.AcceptItemAsync(4, null))
            .ThrowsAsync(new FileNotFoundException("The file for 'clip.md' no longer exists."));

        await viewModel.AcceptItemCommand.ExecuteAsync(4L);

        viewModel.Outcome.Should().Be(Outcome.Failed(
            "The file of clip.md is no longer there. Reject the item, or clip the page again."));
    }

    [Fact]
    public async Task An_item_action_that_fails_names_the_item_and_points_to_the_log()
    {
        var viewModel = await CreateWithClipAsync();
        _inboxService.Setup(service => service.AcceptItemAsync(4, null)).ThrowsAsync(new InvalidOperationException("SQLITE_BUSY"));
        _inboxService.Setup(service => service.RejectItemAsync(4)).ThrowsAsync(new InvalidOperationException("SQLITE_BUSY"));
        _inboxService.Setup(service => service.DeferItemAsync(4)).ThrowsAsync(new InvalidOperationException("SQLITE_BUSY"));

        await viewModel.AcceptItemCommand.ExecuteAsync(4L);
        viewModel.Outcome.Should().Be(Outcome.Failed("clip.md was not accepted. Try again; the log has the reason."));

        await viewModel.RejectItemCommand.ExecuteAsync(4L);
        viewModel.Outcome.Should().Be(Outcome.Failed("clip.md was not rejected. Try again; the log has the reason."));

        await viewModel.DeferItemCommand.ExecuteAsync(4L);
        viewModel.Outcome.Should().Be(Outcome.Failed("clip.md was not deferred. Try again; the log has the reason."));
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_is_not_called_empty()
    {
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ThrowsAsync(new InvalidOperationException("SQLITE_BUSY"));
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);

        await viewModel.InitializeAsync();

        viewModel.IsEmpty.Should().BeFalse();
        viewModel.Outcome.Should().Be(Outcome.Failed(
            "The inbox could not be loaded. Choose Refresh to try again; the log has the reason."));
    }

    [Fact]
    public async Task Generating_previews_can_be_stopped_and_says_so()
    {
        var viewModel = await CreateWithClipAsync();
        _inboxService.Setup(service => service.GenerateAllPreviewsAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return new InboxPreviewRun(0, 0);
            });

        var run = viewModel.GeneratePreviewsCommand.ExecuteAsync(null);
        viewModel.IsGeneratingPreviews.Should().BeTrue();
        viewModel.Outcome!.IsWorking.Should().BeTrue();
        viewModel.GeneratePreviewsCancelCommand.Execute(null);
        await run;

        viewModel.IsGeneratingPreviews.Should().BeFalse();
        viewModel.Outcome.Should().Be(Outcome.Stopped("Stopped. The previews made so far are kept."));
    }

    [Fact]
    public async Task Accept_all_is_live_only_while_something_waits()
    {
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);
        viewModel.AcceptAllCommand.CanExecute(null).Should().BeFalse();

        viewModel = await CreateWithClipAsync();
        viewModel.AcceptAllCommand.CanExecute(null).Should().BeTrue();
    }

    private async Task<InboxViewModel> CreateWithClipAsync()
    {
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync([new InboxItemEntity { Id = 4, FileName = "clip.md", Status = "pending", AddedAt = DateTime.UtcNow }]);
        _inboxService.Setup(service => service.GetStatusCountsAsync()).ReturnsAsync(Pending(1));
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        return viewModel;
    }

    [Fact]
    public async Task AcceptAllCommand_with_failures_does_not_claim_everything_was_accepted()
    {
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        _inboxService.Setup(service => service.AcceptAllPendingAsync(null))
            .ReturnsAsync(new InboxBatchAcceptResult(2, 1, 0, 1));
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);

        await viewModel.AcceptAllCommand.ExecuteAsync(null);

        viewModel.Outcome.Should().Be(Outcome.Partly(
            "Items accepted: 3, already in the vault: 1",
            "Not accepted and still waiting: 1. Try again; the log has the reason."));
    }

    [Fact]
    public async Task AcceptAllCommand_that_accepts_nothing_is_a_failure()
    {
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        _inboxService.Setup(service => service.AcceptAllPendingAsync(null))
            .ReturnsAsync(new InboxBatchAcceptResult(0, 0, 0, 2));
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);

        await viewModel.AcceptAllCommand.ExecuteAsync(null);

        viewModel.Outcome.Should().Be(Outcome.Failed(
            "Not accepted and still waiting: 2. Try again; the log has the reason."));
    }

    [Fact]
    public async Task Status_messages_come_from_the_resources()
    {
        // Every status line is read by key, so another language never shows English here.
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString("Inbox_ItemRejected", It.IsAny<object[]>())).Returns("Element abgelehnt");
        localization.Setup(l => l.GetString("Inbox_AcceptedCount", It.IsAny<object[]>()))
            .Returns((string _, object[] args) => $"Übernommen: {args[0]}");
        localization.Setup(l => l.GetString("Inbox_AcceptedWithVault", It.IsAny<object[]>()))
            .Returns((string _, object[] args) => $"{args[0]}, bereits im Tresor: {args[1]}");
        _inboxService.Setup(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        _inboxService.Setup(service => service.AcceptAllPendingAsync(null))
            .ReturnsAsync(new InboxBatchAcceptResult(0, 1, 0, 0));
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, localization.Object, _operationsDrillInService.Object);

        await viewModel.RejectItemCommand.ExecuteAsync(5L);
        viewModel.Outcome!.Text.Should().Be("Element abgelehnt");

        await viewModel.AcceptAllCommand.ExecuteAsync(null);
        viewModel.Outcome!.Text.Should().Be("Übernommen: 1, bereits im Tresor: 1");
    }

    // The STATUS list showed the service's English status values ("pending", "deferred", ...)
    // in every language, and so did each item's status line.

    [Fact]
    public void StatusFilters_are_named_in_the_users_language_and_keep_the_services_values()
    {
        var english = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);
        var german = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For("de"), _operationsDrillInService.Object);

        english.StatusFilters.Select(option => option.Label)
            .Should().Equal("Waiting", "Accepted", "Rejected", "Deferred", "All");
        german.StatusFilters.Select(option => option.Label)
            .Should().Equal("Wartend", "Angenommen", "Abgelehnt", "Zurückgestellt", "Alle");
        german.StatusFilters.Select(option => option.Value)
            .Should().Equal("pending", "accepted", "rejected", "deferred", "all");
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("zh-CN")]
    public void Every_language_names_each_status_and_no_two_alike(string locale)
    {
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(locale), _operationsDrillInService.Object);

        var labels = viewModel.StatusFilters.Select(option => option.Label).ToList();

        labels.Should().OnlyContain(label => !string.IsNullOrWhiteSpace(label) && !label.StartsWith("Inbox_", StringComparison.Ordinal));
        labels.Should().OnlyHaveUniqueItems("a filter must not read like another one");
    }

    [Fact]
    public async Task FilterByStatusCommand_filters_by_the_value_behind_the_name()
    {
        _inboxService.Setup(service => service.GetAllItemsAsync(It.IsAny<string?>(), 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>());
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For("fr"), _operationsDrillInService.Object);

        await viewModel.FilterByStatusCommand.ExecuteAsync(viewModel.StatusFilters.Single(o => o.Label == "Reporté").Value);
        viewModel.StatusFilter.Should().Be("deferred");
        _inboxService.Verify(service => service.GetAllItemsAsync("deferred", 0, int.MaxValue), Times.Once);

        await viewModel.FilterByStatusCommand.ExecuteAsync(viewModel.StatusFilters.Single(o => o.Label == "Tous").Value);
        viewModel.StatusFilter.Should().Be("all");
        _inboxService.Verify(service => service.GetAllItemsAsync(null, 0, int.MaxValue), Times.Once);
    }

    [Fact]
    public async Task Each_item_shows_its_status_in_the_users_language()
    {
        _inboxService.Setup(service => service.GetAllItemsAsync(null, 0, int.MaxValue))
            .ReturnsAsync(
            [
                new InboxItemEntity { Id = 1, FileName = "a.md", Status = "pending", AddedAt = DateTime.UtcNow },
                new InboxItemEntity { Id = 2, FileName = "b.md", Status = "deferred", AddedAt = DateTime.UtcNow },
                new InboxItemEntity { Id = 3, FileName = "c.md", Status = "accepted", AddedAt = DateTime.UtcNow },
                new InboxItemEntity { Id = 4, FileName = "d.md", Status = "archived", AddedAt = DateTime.UtcNow },
            ]);
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For("es"), _operationsDrillInService.Object);

        await viewModel.FilterByStatusCommand.ExecuteAsync("all");

        viewModel.InboxItems.Select(item => item.StatusLabel)
            .Should().Equal("En espera", "Aplazado", "Aceptado", "archived");
        viewModel.InboxItems.Select(item => item.Status)
            .Should().Equal("pending", "deferred", "accepted", "archived");
    }

    [Fact]
    public async Task RefreshCommand_picks_up_items_that_arrived_while_the_page_was_open()
    {
        _inboxService.SetupSequence(service => service.GetAllItemsAsync("pending", 0, int.MaxValue))
            .ReturnsAsync(Array.Empty<InboxItemEntity>())
            .ReturnsAsync(
            [
                new InboxItemEntity { Id = 3, FileName = "clip.md", FileType = "Markdown", Status = "pending", AddedAt = DateTime.UtcNow },
            ]);
        _inboxService.Setup(service => service.GetStatusCountsAsync()).ReturnsAsync(Pending(1));
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        var viewModel = new InboxViewModel(_inboxService.Object, _collectionService.Object, ReswLocalization.For(), _operationsDrillInService.Object);
        await viewModel.InitializeAsync();
        viewModel.IsEmpty.Should().BeTrue();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.InboxItems.Should().ContainSingle().Which.FileName.Should().Be("clip.md");
        viewModel.IsEmpty.Should().BeFalse();
        viewModel.PendingCount.Should().Be(1);
    }
}

