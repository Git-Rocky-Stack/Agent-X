using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Helpers;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class CollectionManagerViewModelTests
{
    private readonly Mock<ICollectionService> _collectionService = new();
    private readonly Mock<ISyncService> _sync = new();
    private readonly Mock<IDocumentService> _documentService = new();
    private readonly Mock<ILocalizationService> _localization = KeyEchoingLocalization();

    // -- Rename ---------------------------------------------------------------

    [Theory]
    [InlineData(" Research ", "Research")]
    [InlineData("Reserach", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public async Task RenameCollectionCommand_StoresANewNameAndNothingElse(string? answer, string? stored)
    {
        var viewModel = CreateViewModel();
        var item = new CollectionDisplayItem { Id = 4, Name = "Reserach", Description = "typo" };
        string? offered = null;
        viewModel.AskForNameAsync = name =>
        {
            offered = name;
            return Task.FromResult(answer);
        };

        await viewModel.RenameCollectionCommand.ExecuteAsync(item);

        offered.Should().Be("Reserach");
        item.Name.Should().Be(stored ?? "Reserach");
        _collectionService.Verify(
            service => service.UpdateCollectionAsync(4, stored!, (string?)"typo"), Times.Exactly(stored is null ? 0 : 1));
        _collectionService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RenameCollectionCommand_WhenTheServiceFails_KeepsTheNameAndSaysSo()
    {
        _collectionService.Setup(service => service.UpdateCollectionAsync(4, "Research", It.IsAny<string?>()!))
            .ThrowsAsync(new InvalidOperationException("disk"));
        var viewModel = CreateViewModel();
        var item = new CollectionDisplayItem { Id = 4, Name = "Reserach" };
        viewModel.AskForNameAsync = _ => Task.FromResult<string?>("Research");

        await viewModel.RenameCollectionCommand.ExecuteAsync(item);

        item.Name.Should().Be("Reserach");
        viewModel.ListOutcome.Should().Be(Outcome.Failed("[CollMgr_RenameFailed]"));
    }

    // -- Multi-select ---------------------------------------------------------
    // Selection state has to live on the item so a checkbox can bind to it; the id list
    // alone cannot drive a per-row control.

    [Fact]
    public void ToggleCollectionSelectionCommand_MarksTheItemSelected()
    {
        var viewModel = CreateViewModel();
        var item = new CollectionDisplayItem { Id = 9, Name = "Finance" };
        viewModel.Collections.Add(item);

        viewModel.ToggleCollectionSelectionCommand.Execute(9L);

        item.IsSelected.Should().BeTrue();
        viewModel.SelectedCount.Should().Be(1);

        viewModel.ToggleCollectionSelectionCommand.Execute(9L);

        item.IsSelected.Should().BeFalse();
        viewModel.SelectedCount.Should().Be(0);
    }

    [Fact]
    public void SelectAllCollectionsCommand_MarksEveryItemSelected()
    {
        var viewModel = CreateViewModel();
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 1, Name = "A" });
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 2, Name = "B" });

        viewModel.SelectAllCollectionsCommand.Execute(null);

        viewModel.Collections.Should().OnlyContain(item => item.IsSelected);
        viewModel.SelectedCount.Should().Be(2);
    }

    [Fact]
    public void ToggleMultiSelectCommand_WhenSwitchedOff_ClearsEveryItemSelection()
    {
        var viewModel = CreateViewModel();
        var item = new CollectionDisplayItem { Id = 1, Name = "A" };
        viewModel.Collections.Add(item);
        viewModel.ToggleMultiSelectCommand.Execute(null);
        viewModel.SelectAllCollectionsCommand.Execute(null);

        viewModel.ToggleMultiSelectCommand.Execute(null);

        viewModel.IsMultiSelectMode.Should().BeFalse();
        item.IsSelected.Should().BeFalse();
        viewModel.SelectedCount.Should().Be(0);
    }

    [Fact]
    public async Task BulkDeleteCollectionsCommand_DeletesEverySelectedCollection()
    {
        _collectionService.Setup(service => service.GetRootCollectionsAsync()).ReturnsAsync([]);
        _collectionService.Setup(service => service.GetCollectionCountAsync()).ReturnsAsync(0);

        var viewModel = CreateViewModel();
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 1, Name = "A" });
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 2, Name = "B" });
        viewModel.SelectAllCollectionsCommand.Execute(null);

        await viewModel.BulkDeleteCollectionsCommand.ExecuteAsync(null);

        _collectionService.Verify(service => service.DeleteCollectionAsync(1, false), Times.Once);
        _collectionService.Verify(service => service.DeleteCollectionAsync(2, false), Times.Once);
        viewModel.SelectedCount.Should().Be(0);
    }

    // Delete keeps sub-collections visible
    // The service moves a deleted collection's children up to its parent, but the list
    // removed the row together with its children, hiding them until a refresh.

    [Fact]
    public async Task DeleteCollectionCommand_MovesTheChildrenIntoTheDeletedRowsPlace()
    {
        _collectionService.Setup(service => service.GetCollectionCountAsync()).ReturnsAsync(3);
        var viewModel = CreateViewModel();
        var first = new CollectionDisplayItem { Id = 1, Name = "First" };
        var parent = new CollectionDisplayItem { Id = 2, Name = "Parent" };
        var childA = new CollectionDisplayItem { Id = 3, Name = "Child A", ParentCollectionId = 2 };
        var childB = new CollectionDisplayItem { Id = 4, Name = "Child B", ParentCollectionId = 2 };
        parent.Children.Add(childA);
        parent.Children.Add(childB);
        var last = new CollectionDisplayItem { Id = 5, Name = "Last" };
        viewModel.Collections.Add(first);
        viewModel.Collections.Add(parent);
        viewModel.Collections.Add(last);

        await viewModel.DeleteCollectionCommand.ExecuteAsync(2L);

        _collectionService.Verify(service => service.DeleteCollectionAsync(2, false), Times.Once);
        viewModel.Collections.Select(c => c.Id).Should().Equal(1L, 3L, 4L, 5L);
        childA.ParentCollectionId.Should().BeNull();
        childB.ParentCollectionId.Should().BeNull();
    }

    [Fact]
    public async Task DeleteCollectionCommand_NestedCollection_HandsItsChildrenToItsParent()
    {
        _collectionService.Setup(service => service.GetCollectionCountAsync()).ReturnsAsync(2);
        var viewModel = CreateViewModel();
        var root = new CollectionDisplayItem { Id = 1, Name = "Root" };
        var middle = new CollectionDisplayItem { Id = 2, Name = "Middle", ParentCollectionId = 1 };
        var leaf = new CollectionDisplayItem { Id = 3, Name = "Leaf", ParentCollectionId = 2 };
        middle.Children.Add(leaf);
        root.Children.Add(middle);
        viewModel.Collections.Add(root);

        await viewModel.DeleteCollectionCommand.ExecuteAsync(2L);

        root.Children.Should().ContainSingle().Which.Should().BeSameAs(leaf);
        leaf.ParentCollectionId.Should().Be(1);
    }

    // --- Delete asks first ---
    // Deleting one collection ran on a single click, while Delete Selected asked first. Both now
    // ask through the same page-supplied confirmation, and nothing is deleted without a yes.

    [Fact]
    public async Task DeletingCollections_SaysThatSyncDeletesThemElsewhereToo()
    {
        _sync.Setup(s => s.DeletionReachesOthersAsync(DeletedKinds.Collection, new long[] { 7 })).ReturnsAsync(true);
        var viewModel = CreateViewModel(ReswLocalization.For());
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 7, Name = "Tax 2025" });
        viewModel.SelectedCollectionIds.Add(7);
        var messages = new List<string>();
        viewModel.ConfirmDestructiveActionAsync = request =>
        {
            messages.Add(request.Message);
            return Task.FromResult(false);
        };

        await viewModel.DeleteCollectionCommand.ExecuteAsync(7L);
        await viewModel.BulkDeleteCollectionsCommand.ExecuteAsync(null);

        messages.Should().HaveCount(2).And.OnlyContain(message =>
            message.EndsWith("\n\n" + ReswLocalization.For().GetString("Sync_DeletionNote")));
    }

    [Fact]
    public async Task DeleteCollectionCommand_AsksWithTheCollectionsName_AndDeletesOnlyOnConfirm()
    {
        _collectionService.Setup(service => service.GetCollectionCountAsync()).ReturnsAsync(0);
        var viewModel = CreateViewModel();
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 7, Name = "Tax 2025" });
        var requests = new List<ConfirmationRequest>();
        viewModel.ConfirmDestructiveActionAsync = request =>
        {
            requests.Add(request);
            return Task.FromResult(true);
        };

        await viewModel.DeleteCollectionCommand.ExecuteAsync(7L);

        requests.Should().ContainSingle().Which.Should().Be(new ConfirmationRequest(
            "[CollMgr_DeleteConfirmTitle]",
            "[CollMgr_DeleteConfirmMessage] Tax 2025",
            "[CollMgr_DeleteConfirmButton]",
            "[CollMgr_ConfirmCancelButton]"));
        _collectionService.Verify(service => service.DeleteCollectionAsync(7, false), Times.Once);
        viewModel.Collections.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteCollectionCommand_WhenCancelled_DeletesNothing()
    {
        var viewModel = CreateViewModel();
        var item = new CollectionDisplayItem { Id = 7, Name = "Tax 2025" };
        viewModel.Collections.Add(item);
        viewModel.ConfirmDestructiveActionAsync = _ => Task.FromResult(false);

        await viewModel.DeleteCollectionCommand.ExecuteAsync(7L);

        _collectionService.Verify(
            service => service.DeleteCollectionAsync(It.IsAny<long>(), It.IsAny<bool>()), Times.Never);
        viewModel.Collections.Should().ContainSingle().Which.Should().BeSameAs(item);
    }

    [Fact]
    public async Task DeleteCollectionCommand_WithoutAConfirmationHandler_DeletesNothing()
    {
        var viewModel = CreateViewModel();
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 7, Name = "Tax 2025" });
        viewModel.ConfirmDestructiveActionAsync = null;

        await viewModel.DeleteCollectionCommand.ExecuteAsync(7L);

        _collectionService.Verify(
            service => service.DeleteCollectionAsync(It.IsAny<long>(), It.IsAny<bool>()), Times.Never);
        viewModel.Collections.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteCollectionCommand_WhenTheDialogFails_DeletesNothing()
    {
        var viewModel = CreateViewModel();
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 7, Name = "Tax 2025" });
        viewModel.ConfirmDestructiveActionAsync = _ => throw new InvalidOperationException("A dialog is already open.");

        await viewModel.DeleteCollectionCommand.ExecuteAsync(7L);

        _collectionService.Verify(
            service => service.DeleteCollectionAsync(It.IsAny<long>(), It.IsAny<bool>()), Times.Never);
        viewModel.Collections.Should().ContainSingle();
    }

    [Fact]
    public async Task BulkDeleteCollectionsCommand_AsksWithTheCount_AndKeepsTheSelectionWhenCancelled()
    {
        var viewModel = CreateViewModel();
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 1, Name = "A" });
        viewModel.Collections.Add(new CollectionDisplayItem { Id = 2, Name = "B" });
        viewModel.ToggleMultiSelectCommand.Execute(null);
        viewModel.SelectAllCollectionsCommand.Execute(null);
        ConfirmationRequest? asked = null;
        viewModel.ConfirmDestructiveActionAsync = request =>
        {
            asked = request;
            return Task.FromResult(false);
        };

        await viewModel.BulkDeleteCollectionsCommand.ExecuteAsync(null);

        asked.Should().NotBeNull();
        asked!.Title.Should().Be("[CollMgr_BulkDeleteConfirmTitle]");
        asked.Message.Should().Be("[CollMgr_BulkDeleteConfirmMessage] 2");
        asked.ConfirmText.Should().Be("[CollMgr_DeleteConfirmButton]");
        _collectionService.Verify(
            service => service.DeleteCollectionAsync(It.IsAny<long>(), It.IsAny<bool>()), Times.Never);
        viewModel.SelectedCount.Should().Be(2, "a cancelled delete keeps the selection to adjust");
        viewModel.IsMultiSelectMode.Should().BeTrue();
    }

    // -- Move -----------------------------------------------------------------

    [Fact]
    public async Task MoveCollectionCommand_ForATopLevelCollection_OffersTheOtherTopLevelCollections()
    {
        var viewModel = CreateViewModelWith(Collection(1, "Research"), Collection(2, "Finance"), Collection(3, "Travel"));

        (await DestinationsOfferedAsync(viewModel, viewModel.Collections[0])).Should().Equal(
            new CollectionMoveDestination(2, "Finance"),
            new CollectionMoveDestination(3, "Travel"));
    }

    [Fact]
    public async Task MoveCollectionCommand_ForASubCollection_OffersTheTopLevelAndTheOtherParents()
    {
        var viewModel = CreateViewModelWith(Collection(1, "Research", Collection(4, "Papers")), Collection(2, "Finance"));

        (await DestinationsOfferedAsync(viewModel, viewModel.Collections[0].Children[0])).Should().Equal(
            new CollectionMoveDestination(null, "[CollMgr_MoveToTopLevel]"),
            new CollectionMoveDestination(2, "Finance"));
    }

    [Fact]
    public async Task MoveCollectionCommand_ForACollectionWithSubCollections_OffersNowhere()
    {
        // The list shows two levels: its sub-collections would sink to a third one.
        var viewModel = CreateViewModelWith(Collection(1, "Research", Collection(4, "Papers")), Collection(2, "Finance"));

        (await DestinationsOfferedAsync(viewModel, viewModel.Collections[0])).Should().BeEmpty();
    }

    [Fact]
    public async Task MoveCollectionCommand_NestsATopLevelCollectionUnderAnother()
    {
        var research = Collection(1, "Research");
        var finance = Collection(2, "Finance");
        var viewModel = CreateViewModelWith(research, finance);
        viewModel.AskForDestinationAsync = ChooseFirst;

        await viewModel.MoveCollectionCommand.ExecuteAsync(research);

        _collectionService.Verify(service => service.MoveCollectionAsync(1, 2), Times.Once);
        viewModel.Collections.Should().Equal(finance);
        finance.Children.Should().Equal(research);
        research.ParentCollectionId.Should().Be(2);
    }

    [Fact]
    public async Task MoveCollectionCommand_MovesASubCollectionToTheTopLevel()
    {
        var child = Collection(4, "Papers");
        var parent = Collection(1, "Research", child);
        var viewModel = CreateViewModelWith(parent);
        viewModel.AskForDestinationAsync = ChooseFirst;

        await viewModel.MoveCollectionCommand.ExecuteAsync(child);

        _collectionService.Verify(service => service.MoveCollectionAsync(4, null), Times.Once);
        parent.Children.Should().BeEmpty();
        viewModel.Collections.Should().Equal(parent, child);
        child.ParentCollectionId.Should().BeNull();
    }

    [Fact]
    public async Task MoveCollectionCommand_WhenTheServiceFails_LeavesTheListAndSaysSo()
    {
        _collectionService.Setup(service => service.MoveCollectionAsync(1, 2))
            .ThrowsAsync(new InvalidOperationException("Target parent collection 2 not found."));
        var research = Collection(1, "Research");
        var finance = Collection(2, "Finance");
        var viewModel = CreateViewModelWith(research, finance);
        viewModel.AskForDestinationAsync = ChooseFirst;

        await viewModel.MoveCollectionCommand.ExecuteAsync(research);

        viewModel.Collections.Should().Equal(research, finance);
        finance.Children.Should().BeEmpty();
        research.ParentCollectionId.Should().BeNull();
        research.Outcome.Should().Be(Outcome.Failed("[CollMgr_MoveFailed]"));
    }

    [Fact]
    public async Task MoveCollectionCommand_WhenTheUserCancels_MovesNothing()
    {
        var research = Collection(1, "Research");
        var viewModel = CreateViewModelWith(research, Collection(2, "Finance"));
        viewModel.AskForDestinationAsync = _ => Task.FromResult<CollectionMoveDestination?>(null);

        await viewModel.MoveCollectionCommand.ExecuteAsync(research);

        _collectionService.Verify(
            service => service.MoveCollectionAsync(It.IsAny<long>(), It.IsAny<long?>()), Times.Never);
    }

    private static CollectionDisplayItem Collection(long id, string name, params CollectionDisplayItem[] children)
    {
        var collection = new CollectionDisplayItem { Id = id, Name = name };
        foreach (var child in children)
        {
            child.ParentCollectionId = id;
            collection.Children.Add(child);
        }

        return collection;
    }

    private CollectionManagerViewModel CreateViewModelWith(params CollectionDisplayItem[] collections)
    {
        var viewModel = CreateViewModel();
        foreach (var collection in collections)
        {
            viewModel.Collections.Add(collection);
        }

        return viewModel;
    }

    private static Task<CollectionMoveDestination?> ChooseFirst(CollectionMoveRequest request) =>
        Task.FromResult<CollectionMoveDestination?>(request.Destinations[0]);

    private static async Task<IReadOnlyList<CollectionMoveDestination>> DestinationsOfferedAsync(
        CollectionManagerViewModel viewModel, CollectionDisplayItem collection)
    {
        CollectionMoveRequest? asked = null;
        viewModel.AskForDestinationAsync = request =>
        {
            asked = request;
            return Task.FromResult<CollectionMoveDestination?>(null);
        };

        await viewModel.MoveCollectionCommand.ExecuteAsync(collection);

        asked!.Name.Should().Be(collection.Name);
        return asked.Destinations;
    }

    [Fact]
    public async Task InitializeAsync_ShowsTheStoredDocumentCount()
    {
        // The count was taken from the document links, which the collection tree does not
        // load, so every collection showed 0 documents.
        _collectionService.Setup(service => service.GetRootCollectionsAsync())
            .ReturnsAsync(new[]
            {
                new CollectionEntity
                {
                    Id = 1,
                    Name = "Research",
                    DocumentCount = 7,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                }
            });
        _collectionService.Setup(service => service.GetCollectionCountAsync()).ReturnsAsync(1);
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.Collections.Should().ContainSingle().Which.DocumentCount.Should().Be(7);
    }

    // --- Add Documents ---
    // Add Documents imported the picked files and added only the newly created documents: a
    // file already in the vault was dropped as a duplicate without a word, so it never
    // reached the collection, and failures were only logged.

    [Fact]
    public async Task AddFilesToCollectionCommand_AddsTheExistingDocumentForADuplicateFile()
    {
        var report = new DocumentImportReport();
        report.Imported.Add(Document(5, @"C:\docs\new.md"));
        report.Duplicates.Add(new DocumentImportDuplicate(@"C:\docs\copy.pdf", 7, "original.pdf"));
        _documentService.Setup(s => s.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), null, false, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        _collectionService.Setup(s => s.AddDocumentToCollectionAsync(It.IsAny<long>(), 3)).ReturnsAsync(true);
        var viewModel = await CreateViewModelWithSelectedCollectionAsync(3);

        await viewModel.AddFilesToCollectionCommand.ExecuteAsync(new[] { @"C:\docs\new.md", @"C:\docs\copy.pdf" });

        _collectionService.Verify(s => s.AddDocumentToCollectionAsync(5, 3), Times.Once);
        _collectionService.Verify(s => s.AddDocumentToCollectionAsync(7, 3), Times.Once);
        viewModel.SelectedCollection!.Outcome.Should().Be(Outcome.Done("[CollMgr_DocumentsAdded] 2"));
    }

    [Fact]
    public async Task AddFilesToCollectionCommand_CountsDocumentsThatWereAlreadyInTheCollection()
    {
        var report = new DocumentImportReport();
        report.Duplicates.Add(new DocumentImportDuplicate(@"C:\docs\copy.pdf", 7, "original.pdf"));
        _documentService.Setup(s => s.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), null, false, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        _collectionService.Setup(s => s.AddDocumentToCollectionAsync(7, 3)).ReturnsAsync(false);
        var viewModel = await CreateViewModelWithSelectedCollectionAsync(3);

        await viewModel.AddFilesToCollectionCommand.ExecuteAsync(new[] { @"C:\docs\copy.pdf" });

        viewModel.SelectedCollection!.Outcome.Should().Be(Outcome.Done("[CollMgr_AlreadyThereCount] 1"));
    }

    [Fact]
    public async Task AddFilesToCollectionCommand_NamesEveryFileThatDidNotArriveAndWhy()
    {
        var report = new DocumentImportReport();
        report.Imported.Add(Document(5, @"C:\docs\new.md"));
        report.Imported.Add(Document(6, @"C:\docs\gone.md"));
        report.Failed.Add(new DocumentImportFailure(@"C:\docs\notes.zzz", DocumentImportProblem.UnsupportedType));
        _documentService.Setup(s => s.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), null, false, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        _collectionService.Setup(s => s.AddDocumentToCollectionAsync(5, 3)).ReturnsAsync(true);
        _collectionService.Setup(s => s.AddDocumentToCollectionAsync(6, 3))
            .ThrowsAsync(new InvalidOperationException("Document 6 not found."));
        var viewModel = await CreateViewModelWithSelectedCollectionAsync(3, ReswLocalization.For());

        await viewModel.AddFilesToCollectionCommand.ExecuteAsync(
            new[] { @"C:\docs\new.md", @"C:\docs\gone.md", @"C:\docs\notes.zzz" });

        viewModel.SelectedCollection!.Outcome.Should().Be(Outcome.Partly(
            "Documents added: 1",
            "Not added: 2\n" +
            "notes.zzz: Agent-X cannot read this type of file.\n" +
            "gone.md: It is in the Knowledge Vault but was not added here; the log has the reason."));
    }

    [Fact]
    public async Task AddFilesToCollectionCommand_KeepsItsResultWithItsCollection()
    {
        // The user may open another collection, or reload the list, while files are imported.
        var report = new DocumentImportReport();
        report.Imported.Add(Document(5, @"C:\docs\new.md"));
        var import = new TaskCompletionSource<DocumentImportReport>();
        _documentService.Setup(s => s.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), null, false, null, It.IsAny<CancellationToken>()))
            .Returns(import.Task);
        _collectionService.Setup(s => s.AddDocumentToCollectionAsync(5, 3)).ReturnsAsync(true);
        _collectionService.Setup(s => s.GetRootCollectionsAsync()).ReturnsAsync(
            [new CollectionEntity { Id = 3, Name = "Research" }, new CollectionEntity { Id = 4, Name = "Finance" }]);
        _collectionService.Setup(s => s.GetDocumentsInCollectionAsync(4)).ReturnsAsync([]);
        var viewModel = await CreateViewModelWithSelectedCollectionAsync(3);

        var adding = viewModel.AddFilesToCollectionCommand.ExecuteAsync(new[] { @"C:\docs\new.md" });
        viewModel.SelectedCollection!.Outcome!.IsWorking.Should().BeTrue();
        await viewModel.InitializeAsync();
        viewModel.SelectedCollection!.Outcome!.IsWorking.Should().BeTrue("the import is still going on");
        await viewModel.SelectCollectionCommand.ExecuteAsync(viewModel.Collections[1]);
        import.SetResult(report);
        await adding;

        viewModel.Collections[1].Outcome.Should().BeNull();
        viewModel.Collections[0].Outcome.Should().Be(Outcome.Done("[CollMgr_DocumentsAdded] 1"));
        viewModel.Collections[0].DocumentCount.Should().Be(1);
    }

    [Fact]
    public async Task OpeningAnotherCollection_ForgetsAResultThatHasBeenSeen()
    {
        _collectionService.Setup(s => s.GetDocumentsInCollectionAsync(It.IsAny<long>())).ReturnsAsync([]);
        var research = Collection(1, "Research");
        var finance = Collection(2, "Finance");
        var viewModel = CreateViewModelWith(research, finance);
        await viewModel.SelectCollectionCommand.ExecuteAsync(research);
        research.Outcome = Outcome.Done("Documents added: 1");

        await viewModel.SelectCollectionCommand.ExecuteAsync(finance);

        research.Outcome.Should().BeNull();
    }

    [Fact]
    public async Task AddFilesToCollectionCommand_RefreshesTheCollectionsDocumentsAndCount()
    {
        var report = new DocumentImportReport();
        report.Imported.Add(Document(5, @"C:\docs\new.md"));
        _documentService.Setup(s => s.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), null, false, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        _collectionService.Setup(s => s.AddDocumentToCollectionAsync(5, 3)).ReturnsAsync(true);
        var viewModel = await CreateViewModelWithSelectedCollectionAsync(3);
        _collectionService.Setup(s => s.GetDocumentsInCollectionAsync(3))
            .ReturnsAsync(new[] { Document(4, @"C:\docs\old.md"), Document(5, @"C:\docs\new.md") });

        await viewModel.AddFilesToCollectionCommand.ExecuteAsync(new[] { @"C:\docs\new.md" });

        viewModel.SelectedCollectionDocuments.Select(d => d.Id).Should().Equal(4L, 5L);
        viewModel.SelectedCollection!.DocumentCount.Should().Be(2);
    }

    /// <summary>
    /// A view model whose page confirms every delete, as a user who clicks Delete would.
    /// Tests of the confirmation itself replace the handler.
    /// </summary>
    // -- Texts in the user's language --
    // Errors, the add-documents failure line and the new collection's "Just now" were English
    // literals, and dates were always written in the English order.

    [Fact]
    public async Task CreateCollectionCommand_WhenTheServiceFails_ExplainsInTheUsersLanguage()
    {
        _collectionService.Setup(service => service.CreateCollectionAsync("Research", null, null))
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var viewModel = CreateViewModel(ReswLocalization.For("fr"));
        viewModel.NewCollectionName = "Research";

        await viewModel.CreateCollectionCommand.ExecuteAsync(null);

        viewModel.ListOutcome.Should().Be(
            Outcome.Failed("La collection n'a pas été créée. Réessayez ; le journal en donne la raison."));
    }

    [Fact]
    public async Task AddFilesToCollectionCommand_NamesTheFirstFailureInTheUsersLanguage()
    {
        var path = Path.Combine("docs", "notes.zzz");
        var report = new DocumentImportReport();
        report.Failed.Add(new DocumentImportFailure(path, DocumentImportProblem.UnsupportedType));
        _documentService.Setup(s => s.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), null, false, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        var viewModel = await CreateViewModelWithSelectedCollectionAsync(3, ReswLocalization.For("zh-CN"));

        await viewModel.AddFilesToCollectionCommand.ExecuteAsync(new[] { path });

        viewModel.SelectedCollection!.Outcome.Should().Be(Outcome.Failed("notes.zzz：Agent-X 无法读取此类文件。"));
    }

    // -- Lists that could not be read --
    // A failed read emptied the list and was only logged: the page then looked like one without
    // collections, or claimed that the open collection had no documents.

    [Fact]
    public async Task InitializeAsync_WhenTheListCannotBeRead_KeepsTheRowsAndSaysSo()
    {
        _collectionService.Setup(s => s.GetRootCollectionsAsync()).ThrowsAsync(new InvalidOperationException("locked"));
        var viewModel = CreateViewModelWith(Collection(1, "Research"));

        await viewModel.InitializeAsync();

        viewModel.Collections.Should().ContainSingle();
        viewModel.ListOutcome.Should().Be(Outcome.Failed("[CollMgr_LoadFailed]"));
        viewModel.HasNoCollections.Should().BeFalse();
    }

    [Fact]
    public async Task InitializeAsync_WithoutCollections_SaysThatThereAreNone()
    {
        _collectionService.Setup(s => s.GetRootCollectionsAsync()).ReturnsAsync([]);
        var viewModel = CreateViewModel();
        viewModel.HasNoCollections.Should().BeFalse("nobody has looked yet");

        await viewModel.InitializeAsync();

        viewModel.HasNoCollections.Should().BeTrue();
        viewModel.ShowPickHint.Should().BeFalse("there is none to pick");
    }

    [Fact]
    public async Task InitializeAsync_OpensAgainWhatWasOpen()
    {
        _collectionService.Setup(s => s.GetRootCollectionsAsync()).ReturnsAsync(
            [new CollectionEntity { Id = 2, Name = "Finance" }, new CollectionEntity { Id = 3, Name = "Research" }]);
        var viewModel = await CreateViewModelWithSelectedCollectionAsync(3);

        await viewModel.InitializeAsync();

        viewModel.SelectedCollection.Should().BeSameAs(viewModel.Collections[1]);
        viewModel.Collections[1].IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task SelectCollectionCommand_WhenTheDocumentsCannotBeRead_DoesNotCallTheCollectionEmpty()
    {
        _collectionService.Setup(s => s.GetDocumentsInCollectionAsync(1)).ThrowsAsync(new InvalidOperationException("locked"));
        var research = Collection(1, "Research");
        var viewModel = CreateViewModelWith(research);

        await viewModel.SelectCollectionCommand.ExecuteAsync(research);

        viewModel.IsOpenCollectionEmpty.Should().BeFalse();
        research.Outcome.Should().Be(Outcome.Failed("[CollMgr_DocumentsLoadFailed]"));
    }

    [Fact]
    public async Task SelectCollectionCommand_ShowsTheCollectionOpenedLast_WhateverIsReadFirst()
    {
        var slow = new TaskCompletionSource<IReadOnlyList<DocumentEntity>>();
        _collectionService.Setup(s => s.GetDocumentsInCollectionAsync(1)).Returns(slow.Task);
        _collectionService.Setup(s => s.GetDocumentsInCollectionAsync(2)).ReturnsAsync([Document(8, "budget.md")]);
        var research = Collection(1, "Research");
        var finance = Collection(2, "Finance");
        var viewModel = CreateViewModelWith(research, finance);

        var first = viewModel.SelectCollectionCommand.ExecuteAsync(research);
        await viewModel.SelectCollectionCommand.ExecuteAsync(finance);
        slow.SetResult([Document(7, "notes.md")]);
        await first;

        viewModel.SelectedCollectionDocuments.Select(document => document.Id).Should().Equal(8L);
    }

    private CollectionManagerViewModel CreateViewModel(ILocalizationService? localization = null) =>
        new(_collectionService.Object, _documentService.Object, localization ?? _localization.Object, _sync.Object)
        {
            ConfirmDestructiveActionAsync = _ => Task.FromResult(true)
        };

    /// <summary>Returns "[key]" for a text and "[key] arg1, arg2" for a formatted one.</summary>
    private static Mock<ILocalizationService> KeyEchoingLocalization()
    {
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => $"[{key}]");
        localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"[{key}] {string.Join(", ", args)}");
        return localization;
    }

    private async Task<CollectionManagerViewModel> CreateViewModelWithSelectedCollectionAsync(
        long collectionId,
        ILocalizationService? localization = null)
    {
        _collectionService.Setup(s => s.GetDocumentsInCollectionAsync(collectionId))
            .ReturnsAsync(Array.Empty<DocumentEntity>());
        var viewModel = new CollectionManagerViewModel(
            _collectionService.Object, _documentService.Object, localization ?? _localization.Object, _sync.Object);
        var collection = new CollectionDisplayItem { Id = collectionId, Name = "Research" };
        viewModel.Collections.Add(collection);
        await viewModel.SelectCollectionCommand.ExecuteAsync(collection);
        return viewModel;
    }

    private static DocumentEntity Document(long id, string filePath) => new()
    {
        Id = id,
        FileName = Path.GetFileName(filePath),
        FilePath = filePath,
        FileType = "md",
        ContentHash = $"hash-{id}",
        ImportedAt = DateTime.UtcNow,
        FileModifiedAt = DateTime.UtcNow,
        IndexingStatus = "pending",
    };
}
