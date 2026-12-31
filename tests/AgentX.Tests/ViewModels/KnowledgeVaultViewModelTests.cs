using System.Collections.Concurrent;
using AgentX.App.Services;
using AgentX.App.ViewModels;
using AgentX.Core.AI;
using AgentX.Core.AI.Models;
using AgentX.Core.Data.Entities;
using AgentX.Core.Documents;
using AgentX.Core.Search.Models;
using AgentX.Core.Services.Annotations;
using AgentX.Core.Services.Collections;
using AgentX.Core.Services.Indexing;
using AgentX.Core.Services.Localization;
using AgentX.Core.Services.Sync;
using AgentX.Core.Services.Tagging;
using AgentX.Core.Services.TemporalIdentity;
using AgentX.Core.Services.TemporalIdentity.Models;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Moq;
using Xunit;

namespace AgentX.Tests.ViewModels;

public sealed class KnowledgeVaultViewModelTests
{
    private readonly Mock<IDocumentService> _documentService = new();
    private readonly Mock<ISyncService> _sync = new();
    private readonly Mock<IIndexingService> _indexingService = new();
    private readonly Mock<IAiService> _aiService = new();
    private readonly Mock<IAutoTagService> _autoTagService = new();
    private readonly Mock<ICollectionService> _collectionService = new();
    private readonly Mock<IWorkflowLaunchService> _workflowLaunchService = new();
    private readonly Mock<IOperationsDrillInService> _operationsDrillInService = new();

    [Fact]
    public async Task InitializeAsync_batch_loads_tags_for_documents()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(1, "alpha.md"),
                CreateDocument(2, "beta.pdf"),
            ]);

        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(2L);
        _documentService.Setup(service => service.GetTotalStorageBytesAsync()).ReturnsAsync(3_072L);

        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(1);
        _indexingService.SetupGet(service => service.IsProcessing).Returns(false);

        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(
                It.Is<IReadOnlyList<long>>(ids => ids.Count == 2 && ids[0] == 1L && ids[1] == 2L)))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>
            {
                [1] =
                [
                    new TagEntity { Id = 11, Name = "research" }
                ],
                [2] =
                [
                    new TagEntity { Id = 12, Name = "policy" },
                    new TagEntity { Id = 13, Name = "urgent" }
                ]
            });

        _autoTagService.Setup(service => service.GetAllTagsAsync())
            .ReturnsAsync(
            [
                new TagEntity { Id = 11, Name = "research", ColorHex = "#111111" },
                new TagEntity { Id = 12, Name = "policy", ColorHex = "#222222" },
                new TagEntity { Id = 13, Name = "urgent", ColorHex = "#333333" }
            ]);

        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());

        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        _autoTagService.Verify(
            service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()),
            Times.Once);
        _autoTagService.Verify(
            service => service.GetTagsForDocumentAsync(It.IsAny<long>()),
            Times.Never);

        viewModel.Documents.Should().HaveCount(2);
        viewModel.Documents[0].Tags.Should().Equal("research");
        viewModel.Documents[1].Tags.Should().Equal("policy", "urgent");
        viewModel.TagOptions.Should().Equal(
            new FilterOption<string>(null, "All tags"),
            new FilterOption<string>("research", "research"),
            new FilterOption<string>("policy", "policy"),
            new FilterOption<string>("urgent", "urgent"));
        viewModel.SelectedTagOption.Should().Be(viewModel.TagOptions[0]);
    }

    [Fact]
    public async Task LaunchDocumentInWorkflowAsync_stages_request_and_navigates()
    {
        WorkflowLaunchRequest? stagedRequest = null;
        string? navigatedPage = null;

        _documentService.Setup(service => service.GetDocumentAsync(7))
            .ReturnsAsync(new DocumentEntity
            {
                Id = 7,
                FileName = "QuarterlyPlan.pdf",
                FilePath = @"C:\docs\QuarterlyPlan.pdf",
                FileType = "pdf",
                ContentHash = "hash-7",
                ImportedAt = new DateTime(2026, 4, 23, 8, 0, 0, DateTimeKind.Utc),
                FileModifiedAt = new DateTime(2026, 4, 23, 8, 0, 0, DateTimeKind.Utc),
                IndexingStatus = "completed",
                Summary = "Plan summary",
                ExtractedTitle = "Quarterly Planning Overview"
            });
        _documentService.Setup(service => service.GetDocumentPreviewTextAsync(7, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Preview excerpt");
        _workflowLaunchService.Setup(service => service.StageRequest(It.IsAny<WorkflowLaunchRequest>()))
            .Callback<WorkflowLaunchRequest>(request => stagedRequest = request);

        var viewModel = CreateViewModel();
        viewModel.NavigateRequested = (page, _) => navigatedPage = page;

        await viewModel.LaunchDocumentInWorkflowCommand.ExecuteAsync(7L);

        stagedRequest.Should().NotBeNull();
        stagedRequest!.InputText.Should().Contain("Source: Knowledge Vault document");
        stagedRequest.InputText.Should().Contain("Document: QuarterlyPlan.pdf");
        stagedRequest.InputText.Should().Contain("Summary" + Environment.NewLine + "-------" + Environment.NewLine + "Plan summary");
        stagedRequest.InputText.Should().Contain("Document Preview" + Environment.NewLine + "----------------");
        stagedRequest.SourceLabel.Should().Be("Loaded document context from \"QuarterlyPlan.pdf\"");
        stagedRequest.RecommendedWorkflowName.Should().Be("Summarize & Act");
        navigatedPage.Should().Be("Workflows");
    }

    [Fact]
    public async Task LaunchDocumentInWorkflowAsync_words_the_input_in_the_users_language()
    {
        // The headings come from the resources and are underlined to their own length; the
        // recommended workflow keeps its stored name, which the Workflows page matches.
        WorkflowLaunchRequest? stagedRequest = null;
        _documentService.Setup(service => service.GetDocumentAsync(7))
            .ReturnsAsync(new DocumentEntity
            {
                Id = 7,
                FileName = "Plan.pdf",
                FilePath = @"C:\docs\Plan.pdf",
                FileType = "pdf",
                ContentHash = "hash-7",
                IndexingStatus = "completed",
                Summary = "Kurzfassung"
            });
        _documentService.Setup(service => service.GetDocumentPreviewTextAsync(7, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Kurzfassung");
        _workflowLaunchService.Setup(service => service.StageRequest(It.IsAny<WorkflowLaunchRequest>()))
            .Callback<WorkflowLaunchRequest>(request => stagedRequest = request);
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString(It.IsAny<string>())).Returns((string key) => key);
        localization.Setup(l => l.GetString("Vault_WorkflowSummaryHeading")).Returns("Zusammenfassung");
        localization.Setup(l => l.GetString(It.IsAny<string>(), It.IsAny<object[]>()))
            .Returns((string key, object[] args) => $"{key}({string.Join(",", args)})");
        var viewModel = CreateViewModel(localization: localization.Object);

        await viewModel.LaunchDocumentInWorkflowCommand.ExecuteAsync(7L);

        stagedRequest!.InputText.Should().Be(string.Join(
            Environment.NewLine,
            "Vault_WorkflowSourceLine",
            "Vault_WorkflowDocumentLine(Plan.pdf)",
            string.Empty,
            "Zusammenfassung",
            "---------------",
            "Kurzfassung"));
        stagedRequest.SourceLabel.Should().Be("Vault_WorkflowSourceLabel(Plan.pdf)");
        stagedRequest.RecommendedWorkflowName.Should().Be("Summarize & Act");
    }

    [Fact]
    public async Task InitializeAsync_consumes_pending_operations_document_request_and_focuses_document()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(1, "alpha.md"),
                CreateDocument(2, "beta.pdf")
            ]);
        _documentService.Setup(service => service.GetDocumentAsync(2))
            .ReturnsAsync(CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(2L);
        _documentService.Setup(service => service.GetTotalStorageBytesAsync()).ReturnsAsync(3_072L);

        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(0);
        _indexingService.SetupGet(service => service.IsProcessing).Returns(false);

        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>());
        _autoTagService.Setup(service => service.GetAllTagsAsync())
            .ReturnsAsync(Array.Empty<TagEntity>());
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _operationsDrillInService.Setup(service => service.ConsumePendingDocumentRequest())
            .Returns(new OperationsDocumentDrillInRequest(2, "Opened imported document \"beta.pdf\" from Operations"));

        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.Documents[0].Id.Should().Be(2);
        viewModel.Documents[0].HasFocusedSourceLabel.Should().BeTrue();
        viewModel.Documents[0].FocusedSourceLabel.Should().Contain("beta.pdf");
        viewModel.SelectedDocument.Should().NotBeNull();
        viewModel.SelectedDocument!.Id.Should().Be(2);
        viewModel.SelectedDocument.HasFocusedSourceLabel.Should().BeTrue();
        viewModel.FocusedDocumentVisibilityHint.Should().BeEmpty();
        viewModel.IsPreviewOpen.Should().BeTrue();
    }

    // -- Navigation payload ---------------------------------------------------
    // Jump-To lists individual documents. Selecting one used to open the vault on an
    // unfiltered list, so the document the user picked was never surfaced.

    [Fact]
    public async Task ApplyNavigationParameterAsync_WithADocumentId_FocusesThatDocument()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(1, "alpha.md"),
                CreateDocument(2, "beta.pdf")
            ]);
        _documentService.Setup(service => service.GetDocumentAsync(2))
            .ReturnsAsync(CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(2L);
        _documentService.Setup(service => service.GetTotalStorageBytesAsync()).ReturnsAsync(3_072L);
        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(0);
        _indexingService.SetupGet(service => service.IsProcessing).Returns(false);
        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>());
        _autoTagService.Setup(service => service.GetAllTagsAsync())
            .ReturnsAsync(Array.Empty<TagEntity>());
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());

        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();
        await viewModel.ApplyNavigationParameterAsync(2L);

        viewModel.Documents[0].Id.Should().Be(2);
        viewModel.SelectedDocument.Should().NotBeNull();
        viewModel.SelectedDocument!.Id.Should().Be(2);
        viewModel.IsPreviewOpen.Should().BeTrue();
    }

    [Fact]
    public async Task ApplyNavigationParameterAsync_ForUnindexedDocuments_ShowsOnlyThose()
    {
        // The Dashboard counts them; opening the vault on the whole list left the user to find them.
        var viewModel = CreateViewModel();
        viewModel.FileTypeFilter = "pdf";

        await viewModel.ApplyNavigationParameterAsync(NavigationIntents.UnindexedDocuments);

        viewModel.StatusFilter.Should().Be(DocumentStatusFilter.NotIndexed);
        viewModel.FileTypeFilter.Should().BeNull("a filter from an earlier visit would hide some of them");
    }

    [Fact]
    public async Task ApplyNavigationParameterAsync_WithNoPayload_SelectsNothing()
    {
        var viewModel = CreateViewModel();

        await viewModel.ApplyNavigationParameterAsync(null);

        viewModel.SelectedDocument.Should().BeNull();
    }

    [Fact]
    public async Task InitializeAsync_widens_filters_for_pending_operations_document_request()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((string? fileTypeFilter, string? statusFilter, string? tagFilter, long? collectionId, DateTime? importedAfter, DateTime? importedBefore, string? sortBy, CancellationToken ct) =>
                statusFilter == "failed"
                    ? [CreateDocument(1, "alpha.md")]
                    : [CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf")]);
        _documentService.Setup(service => service.GetDocumentAsync(2))
            .ReturnsAsync(CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(2L);
        _documentService.Setup(service => service.GetTotalStorageBytesAsync()).ReturnsAsync(3_072L);

        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(0);
        _indexingService.SetupGet(service => service.IsProcessing).Returns(false);

        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>());
        _autoTagService.Setup(service => service.GetAllTagsAsync())
            .ReturnsAsync(Array.Empty<TagEntity>());
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _operationsDrillInService.Setup(service => service.ConsumePendingDocumentRequest())
            .Returns(new OperationsDocumentDrillInRequest(2, "Opened imported document \"beta.pdf\" from Operations"));

        var viewModel = CreateViewModel();
        viewModel.StatusFilter = "failed";

        await viewModel.InitializeAsync();

        viewModel.StatusFilter.Should().BeNull();
        viewModel.Documents[0].Id.Should().Be(2);
        viewModel.SelectedDocument.Should().NotBeNull();
        viewModel.SelectedDocument!.Id.Should().Be(2);
        viewModel.FocusedDocumentVisibilityHint.Should().Be("Filters were widened to show the requested document.");
    }

    [Fact]
    public async Task ClosePreviewCommand_takes_the_note_about_where_the_document_came_from_with_it()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(1, "alpha.md"),
                CreateDocument(2, "beta.pdf")
            ]);
        _documentService.Setup(service => service.GetDocumentAsync(2))
            .ReturnsAsync(CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(2L);
        _documentService.Setup(service => service.GetTotalStorageBytesAsync()).ReturnsAsync(3_072L);

        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(0);
        _indexingService.SetupGet(service => service.IsProcessing).Returns(false);

        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>());
        _autoTagService.Setup(service => service.GetAllTagsAsync())
            .ReturnsAsync(Array.Empty<TagEntity>());
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _operationsDrillInService.Setup(service => service.ConsumePendingDocumentRequest())
            .Returns(new OperationsDocumentDrillInRequest(2, "Opened imported document \"beta.pdf\" from Operations"));

        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();
        viewModel.ClosePreviewCommand.Execute(null);

        viewModel.IsPreviewOpen.Should().BeFalse();
        viewModel.SelectedDocument.Should().BeNull();
        viewModel.FocusedDocumentVisibilityHint.Should().BeEmpty();
        viewModel.Documents.Should().OnlyContain(document => !document.HasFocusedSourceLabel);
    }

    [Fact]
    public async Task SelectDocumentCommand_clears_previous_operations_focus_when_user_moves_away()
    {
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<long?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<DateTime?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                CreateDocument(1, "alpha.md"),
                CreateDocument(2, "beta.pdf")
            ]);
        _documentService.Setup(service => service.GetDocumentAsync(1))
            .ReturnsAsync(CreateDocument(1, "alpha.md"));
        _documentService.Setup(service => service.GetDocumentAsync(2))
            .ReturnsAsync(CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(2L);
        _documentService.Setup(service => service.GetTotalStorageBytesAsync()).ReturnsAsync(3_072L);

        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(0);
        _indexingService.SetupGet(service => service.IsProcessing).Returns(false);

        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>());
        _autoTagService.Setup(service => service.GetAllTagsAsync())
            .ReturnsAsync(Array.Empty<TagEntity>());
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync(Array.Empty<CollectionEntity>());
        _operationsDrillInService.Setup(service => service.ConsumePendingDocumentRequest())
            .Returns(new OperationsDocumentDrillInRequest(2, "Opened imported document \"beta.pdf\" from Operations"));

        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();
        await viewModel.SelectDocumentCommand.ExecuteAsync(1L);

        viewModel.SelectedDocument.Should().NotBeNull();
        viewModel.SelectedDocument!.Id.Should().Be(1);
        viewModel.FocusedDocumentVisibilityHint.Should().BeEmpty();
        viewModel.Documents.Should().OnlyContain(document => !document.HasFocusedSourceLabel);
    }

    // Import outcome
    // Every import used to end with "Successfully imported {count} file(s)", although
    // files that failed were only logged and duplicates were silently dropped.

    [Fact]
    public async Task ImportWithDedupCommand_ReportsTheRealOutcomeInsteadOfClaimingSuccess()
    {
        SetupVault();
        var good = Path.Combine(Path.GetTempPath(), "good.md");
        var bad = Path.Combine(Path.GetTempPath(), "bad.pdf");
        _documentService.Setup(service => service.CheckForDuplicateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DuplicateCheckResult { IsDuplicate = false });
        var report = new DocumentImportReport();
        report.Imported.Add(CreateDocument(1, "good.md"));
        report.Failed.Add(new DocumentImportFailure(bad, DocumentImportProblem.FileMissing));
        _documentService.Setup(service => service.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), false, It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);

        var viewModel = CreateViewModel();
        await viewModel.ImportWithDedupCommand.ExecuteAsync(new[] { good, bad });

        viewModel.IsImporting.Should().BeFalse();
        viewModel.Outcome.Should().Be(Outcome.Partly(
            "Files imported: 1", "Not imported: 1\nbad.pdf: The file is no longer there."));
    }

    [Fact]
    public async Task ImportAllAnywayCommand_ImportsTheDuplicatesInsteadOfSkippingThemAgain()
    {
        // "Import all anyway" re-ran the ordinary import, which rejects duplicates, so the
        // duplicates the user explicitly asked for were never imported.
        SetupVault();
        var clean = Path.Combine(Path.GetTempPath(), "clean.md");
        var duplicate = Path.Combine(Path.GetTempPath(), "copy.md");
        _documentService.Setup(service => service.CheckForDuplicateAsync(clean, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DuplicateCheckResult { IsDuplicate = false });
        _documentService.Setup(service => service.CheckForDuplicateAsync(duplicate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DuplicateCheckResult { IsDuplicate = true, ExistingFileName = "original.md" });
        IReadOnlyList<string>? importedPaths = null;
        bool? allowedDuplicates = null;
        _documentService.Setup(service => service.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), It.IsAny<bool>(), It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<string> paths, long? _, bool allowDuplicates, IProgress<int>? _, CancellationToken _) =>
            {
                importedPaths = paths;
                allowedDuplicates = allowDuplicates;
            })
            .ReturnsAsync(new DocumentImportReport());

        var viewModel = CreateViewModel();
        await viewModel.ImportWithDedupCommand.ExecuteAsync(new[] { clean, duplicate });
        viewModel.ShowDuplicateWarning.Should().BeTrue();

        await viewModel.ImportAllAnywayCommand.ExecuteAsync(null);

        allowedDuplicates.Should().BeTrue();
        importedPaths.Should().BeEquivalentTo(new[] { clean, duplicate });
    }

    [Fact]
    public void DescribeImport_ReadsFromAFolderTheVaultHeldBefore_AsDone()
    {
        // Importing the same folder again was shown as an error.
        var report = new DocumentImportReport();
        report.Duplicates.Add(new DocumentImportDuplicate("c.md", 30, "c-original.md"));
        report.Duplicates.Add(new DocumentImportDuplicate("d.md", 40, "d-original.md"));

        KnowledgeVaultViewModel.DescribeImport(ReswLocalization.For(), report)
            .Should().Be(Outcome.Done("Already in the Knowledge Vault: 2"));

        report.Imported.Add(CreateDocument(1, "a.md"));

        KnowledgeVaultViewModel.DescribeImport(ReswLocalization.For(), report)
            .Should().Be(Outcome.Done("Files imported: 1", "Already in the Knowledge Vault: 2"));
    }

    [Fact]
    public void DescribeImport_MixedBatch_GivesEveryCountAndNamesTheFiles()
    {
        var report = new DocumentImportReport();
        report.Imported.Add(CreateDocument(1, "a.md"));
        var unreadable = CreateDocument(2, "b.pdf");
        unreadable.IndexingStatus = "failed";
        report.Imported.Add(unreadable);
        report.Duplicates.Add(new DocumentImportDuplicate("c.md", 30, "c-original.md"));
        report.Failed.Add(new DocumentImportFailure("e.zzz", DocumentImportProblem.UnsupportedType));

        KnowledgeVaultViewModel.DescribeImport(ReswLocalization.For(), report).Should().Be(Outcome.Partly(
            "Files imported: 2",
            "Already in the Knowledge Vault: 1\n" +
            "No readable text, marked Failed in the Knowledge Vault: 1\n" +
            "Not imported: 1\n" +
            "e.zzz: Agent-X cannot read this type of file."));
    }

    [Fact]
    public async Task HandleDroppedItemsAsync_NamesAFolderThatCouldNotBeRead_NextToWhatWasImported()
    {
        SetupVault();
        _documentService.Setup(service => service.GetSupportedExtensions()).Returns(new HashSet<string> { ".md" });
        _documentService.Setup(service => service.CheckForDuplicateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DuplicateCheckResult { IsDuplicate = false });
        var report = new DocumentImportReport();
        report.Imported.Add(CreateDocument(1, "loose.md"));
        _documentService.Setup(service => service.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), false, It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(report);
        var gone = Path.Combine(Path.GetTempPath(), "agentx-gone-" + Guid.NewGuid().ToString("N"));

        var viewModel = CreateViewModel();
        await viewModel.HandleDroppedItemsAsync(["loose.md"], [gone]);

        viewModel.Outcome!.Text.Should().Be("Files imported: 1");
        viewModel.Outcome.IsDone.Should().BeFalse();
        viewModel.Outcome.Detail.Should().Contain(gone);
    }

    // Bulk operations
    // The service skipped a document it could not delete or re-index and only logged it, so the
    // page looked as if all of them had been dealt with.

    [Fact]
    public async Task BulkDeleteCommand_SaysHowManyDocumentsWereKept()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.BulkDeleteAsync(It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([2L]);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ConfirmDeleteAsync = _ => Task.FromResult(true);
        viewModel.SelectAllDocumentsCommand.Execute(null);

        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        viewModel.Outcome.Should().Be(Outcome.Failed("Not deleted: 1. Try again; the log has the reason."));
    }

    [Fact]
    public async Task BulkReindexCommand_ShowsQueuedRowsAsPending_AndReadsAgainThoseThatWereNot()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var failed = CreateDocument(2, "beta.pdf");
        failed.IndexingStatus = "failed";
        failed.IndexingError = "Source file no longer exists";
        _documentService.Setup(service => service.GetDocumentAsync(2)).ReturnsAsync(failed);
        _documentService.Setup(service => service.BulkReindexAsync(It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([2L]);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.SelectAllDocumentsCommand.Execute(null);

        await viewModel.BulkReindexCommand.ExecuteAsync(null);

        viewModel.Documents.Select(document => document.IndexingStatus).Should().Equal("pending", "failed");
        viewModel.Outcome!.IsFailure.Should().BeTrue();
        viewModel.Outcome.Text.Should().StartWith("Not indexed again: 1.");
    }

    [Fact]
    public async Task ReindexDocumentCommand_WhenItFails_DoesNotLeaveTheRowBeingIndexed()
    {
        SetupVault(CreateDocument(1, "alpha.md"));
        _documentService.Setup(service => service.GetDocumentAsync(1)).ReturnsAsync(CreateDocument(1, "alpha.md"));
        _documentService.Setup(service => service.ReindexDocumentAsync(1, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FileNotFoundException());
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        var before = viewModel.Documents[0].IndexingStatus;

        await viewModel.ReindexDocumentCommand.ExecuteAsync(1L);

        viewModel.Documents[0].IndexingStatus.Should().Be(before).And.NotBe("processing");
        viewModel.Outcome!.IsFailure.Should().BeTrue();
    }

    // Drag and drop
    // The drop handler imported the first dropped folder and returned, discarding every
    // other dropped file and folder.

    [Fact]
    public async Task HandleDroppedItemsAsync_ImportsTheDroppedFilesAndEveryDroppedFolder()
    {
        SetupVault();
        var root = Path.Combine(Path.GetTempPath(), "agentx-drop-" + Guid.NewGuid().ToString("N"));
        try
        {
            var loose = WriteFile(root, "loose.md");
            var first = WriteFile(Path.Combine(root, "a"), "one.md");
            WriteFile(Path.Combine(root, "a"), "skipped.zzz");
            var nested = WriteFile(Path.Combine(root, "b", "nested"), "two.pdf");

            _documentService.Setup(service => service.GetSupportedExtensions())
                .Returns(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".md", ".pdf" });
            _documentService.Setup(service => service.CheckForDuplicateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new DuplicateCheckResult { IsDuplicate = false });
            IReadOnlyList<string>? importedPaths = null;
            _documentService.Setup(service => service.ImportFilesWithReportAsync(
                    It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), It.IsAny<bool>(), It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
                .Callback((IReadOnlyList<string> paths, long? _, bool _, IProgress<int>? _, CancellationToken _) => importedPaths = paths)
                .ReturnsAsync(new DocumentImportReport());

            var viewModel = CreateViewModel();
            await viewModel.HandleDroppedItemsAsync(
                new[] { loose },
                new[] { Path.Combine(root, "a"), Path.Combine(root, "b") });

            importedPaths.Should().BeEquivalentTo(new[] { loose, first, nested });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // Import Files picker
    // The picker offered a fixed list of types, so a format an active plugin adds could only be
    // imported by drag and drop.

    [Fact]
    public void GetImportFileTypes_OffersEveryFormatTheProcessorsRead_IncludingAPluginsFormat()
    {
        _documentService.Setup(service => service.GetSupportedExtensions())
            .Returns(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".pdf", ".md", ".zzz" });

        CreateViewModel().GetImportFileTypes().Should().Equal(".md", ".pdf", ".zzz");
    }

    [Fact]
    public void GetImportFileTypes_AsksTheDocumentServiceEachTime_BecausePluginsComeAndGo()
    {
        var supported = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".pdf" };
        _documentService.Setup(service => service.GetSupportedExtensions()).Returns(() => supported.ToHashSet());
        var viewModel = CreateViewModel();

        viewModel.GetImportFileTypes().Should().Equal(".pdf");
        supported.Add(".zzz");
        viewModel.GetImportFileTypes().Should().Equal(".pdf", ".zzz");
    }

    [Fact]
    public void ToPickerFileTypes_KeepsThePickersRules()
    {
        // Every entry starts with a dot, appears once, and holds only characters the picker takes.
        KnowledgeVaultViewModel.ToPickerFileTypes(new string?[]
            {
                ".PDF", ".pdf", " .md ", "zzz", "*.abc", ".tar.gz", ".c++",
                null, "", "   ", ".", "*", ".*", ".a b", ".x;y", "..dup", ".end.", ".c\\d",
            })
            .Should().Equal(".abc", ".c++", ".md", ".pdf", ".tar.gz", ".zzz");
    }

    // Preview versus multi-select
    // Opening a preview ticked the row's multi-select checkbox, and closing it unticked
    // the row, without changing the ids a bulk delete acts on.

    [Fact]
    public async Task PreviewingADocument_LeavesTheMultiSelectCheckboxesAlone()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetDocumentAsync(It.IsAny<long>()))
            .ReturnsAsync((long id) => CreateDocument(id, "doc.md"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        viewModel.ToggleDocumentSelectionCommand.Execute(1L);
        await viewModel.SelectDocumentCommand.ExecuteAsync(2L);

        viewModel.Documents.Single(d => d.Id == 2).IsSelected.Should().BeFalse();

        await viewModel.SelectDocumentCommand.ExecuteAsync(1L);
        viewModel.ClosePreviewCommand.Execute(null);

        viewModel.Documents.Single(d => d.Id == 1).IsSelected.Should().BeTrue();
        viewModel.SelectedDocumentIds.Should().Equal(1L);
    }

    [Fact]
    public async Task Reload_ReappliesTicksAndDropsSelectionsWhoseRowsAreGone()
    {
        // A reload built fresh, unticked rows while the selected ids survived, so a bulk
        // delete could remove rows shown unchecked, or rows no longer shown at all.
        var visible = new List<DocumentEntity> { CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf") };
        SetupVault();
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => visible.ToList());
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ToggleDocumentSelectionCommand.Execute(1L);
        viewModel.ToggleDocumentSelectionCommand.Execute(2L);

        visible.RemoveAt(1);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.Documents.Should().ContainSingle().Which.IsSelected.Should().BeTrue();
        viewModel.SelectedDocumentIds.Should().Equal(1L);
        viewModel.SelectedCount.Should().Be(1);
    }

    // Indexing state

    [Fact]
    public void DocumentDisplayItem_StatusChange_NotifiesTheLabel()
    {
        // The card binds IndexingStatusLabel, which never reported a change, so it kept
        // showing the old status after a re-index.
        var item = new DocumentDisplayItem { Localization = ReswLocalization.For(), IndexingStatus = "completed" };
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.IndexingStatus = "processing";

        changed.Should().Contain(nameof(DocumentDisplayItem.IndexingStatusLabel));
        item.IndexingStatusLabel.Should().Be("Processing");
    }

    [Fact]
    public void DocumentDisplayItem_Label_ComesFromTheResources()
    {
        var localization = new Mock<ILocalizationService>();
        localization.Setup(l => l.GetString("Vault_StatusPending")).Returns("Ausstehend");
        var item = new DocumentDisplayItem { Localization = localization.Object, IndexingStatus = "pending" };

        item.IndexingStatusLabel.Should().Be("Ausstehend");
    }

    // Date filters

    [Fact]
    public async Task DateFilters_CoverTheWholeChosenDaysAsUtcBounds()
    {
        // ImportedAt is stored in UTC but was compared with the picked day's local
        // midnight, and "before" stopped at the start of the chosen day.
        SetupVault();

        // Each filter change starts a load of its own, and the calls reach the service in any
        // order, so the one with both bounds is looked for among all of them.
        var bounds = new ConcurrentBag<(DateTime? After, DateTime? Before)>();
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string? _, string? _, string? _, long? _, DateTime? after, DateTime? before, string? _, CancellationToken _) =>
                bounds.Add((after, before)))
            .ReturnsAsync(Array.Empty<DocumentEntity>());
        var viewModel = CreateViewModel();

        viewModel.DateAfterFilter = new DateTime(2026, 3, 2);
        viewModel.DateBeforeFilter = new DateTime(2026, 3, 5);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        var endOfLastDay = LocalDayRange.EndUtc(new DateTime(2026, 3, 5));
        bounds.Should().Contain((LocalDayRange.StartUtc(new DateTime(2026, 3, 2)), endOfLastDay));
        endOfLastDay.Should().BeAfter(LocalDayRange.StartUtc(new DateTime(2026, 3, 5)).AddHours(23));
    }

    [Fact]
    public async Task SortBy_IsNoFilter_AndOutlivesClearAll()
    {
        // Any order but the default one used to light Clear All, which then put the order back.
        SetupVault();
        var viewModel = CreateViewModel();

        viewModel.SortBy = "name";
        viewModel.HasActiveFilters.Should().BeFalse("an order hides no document");

        viewModel.TagFilter = "budget";
        await viewModel.ClearFiltersCommand.ExecuteAsync(null);

        viewModel.HasActiveFilters.Should().BeFalse();
        viewModel.SortBy.Should().Be("name");
    }

    [Fact]
    public void AdvancedLabel_CountsTheFiltersBehindTheKey()
    {
        SetupVault();
        var viewModel = CreateViewModel();
        viewModel.AdvancedLabel.Should().Be("Advanced");

        viewModel.StatusFilter = "failed";
        viewModel.TagFilter = "budget";
        viewModel.DateAfterFilter = new DateTime(2026, 3, 2);

        viewModel.AdvancedLabel.Should().Be("Advanced (2)", "the status has its own keys");
    }

    [Fact]
    public async Task IsFirstLoad_IsTrueOnlyWhileThereIsNoListToLookAt()
    {
        SetupVault(new DocumentEntity { Id = 1, FileName = "a.pdf", FilePath = "C:\\a.pdf", FileType = "pdf", IndexingStatus = "completed" });
        var viewModel = CreateViewModel();
        var seen = new List<bool>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(KnowledgeVaultViewModel.IsLoading))
            {
                seen.Add(viewModel.IsFirstLoad);
            }
        };

        await viewModel.InitializeAsync();
        seen.Should().StartWith(true);
        viewModel.HasDocuments.Should().BeTrue();
        seen.Clear();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        seen.Should().NotBeEmpty().And.OnlyContain(first => !first, "the list stays in sight while it is read again");
    }

    // Live indexing updates
    // Rows kept the status they were loaded with: a document imported as "pending" stayed
    // "Pending" with 0 chunks after the background pipeline had indexed it, or failed it.

    [Fact]
    public async Task DocumentIndexed_UpdatesTheRowOnTheContextTheViewModelWasCreatedOn()
    {
        var pending = CreateDocument(1, "alpha.md");
        pending.IndexingStatus = "pending";
        pending.ChunkCount = 0;
        SetupVault(pending);
        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(1);
        var indexed = CreateDocument(1, "alpha.md");
        indexed.ChunkCount = 7;
        _documentService.Setup(service => service.GetDocumentAsync(1)).ReturnsAsync(indexed);

        var ui = new QueuedSynchronizationContext();
        var viewModel = CreateViewModelOn(ui);
        await viewModel.InitializeAsync();
        var row = viewModel.Documents.Single();
        row.IndexingStatus.Should().Be("pending");
        viewModel.IndexingQueueLength.Should().Be(1);

        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(0);
        await Task.Run(() => _indexingService.Raise(service => service.DocumentIndexed += null, _indexingService.Object, 1L));

        row.IndexingStatus.Should().Be("pending", "the event arrives on the indexing thread and is posted to the UI context");
        ui.PendingCount.Should().Be(1);

        ui.RunPending();

        row.IndexingStatus.Should().Be("completed");
        row.IndexingStatusLabel.Should().Be("Indexed");
        row.ChunkCount.Should().Be(7);
        viewModel.IndexingQueueLength.Should().Be(0);
    }

    [Fact]
    public async Task DocumentIndexingFailed_ShowsTheFailureAndItsReasonOnTheRow()
    {
        var pending = CreateDocument(2, "scan.pdf");
        pending.IndexingStatus = "pending";
        SetupVault(pending);
        var failed = CreateDocument(2, "scan.pdf");
        failed.IndexingStatus = "failed";
        failed.IndexingError = "The vector store is not available (disk full).";
        _documentService.Setup(service => service.GetDocumentAsync(2)).ReturnsAsync(failed);

        var ui = new QueuedSynchronizationContext();
        var viewModel = CreateViewModelOn(ui);
        await viewModel.InitializeAsync();

        await Task.Run(() => _indexingService.Raise(
            service => service.DocumentIndexingFailed += null,
            new DocumentIndexingFailedEventArgs(2, failed.IndexingError)));
        ui.RunPending();

        var row = viewModel.Documents.Single();
        row.IndexingStatus.Should().Be("failed");
        row.IndexingStatusLabel.Should().Be("Failed");
        row.IndexingError.Should().Be("The vector store is not available (disk full).");
        row.HasIndexingFailureReason.Should().BeTrue();
        row.IndexingFailureReason.Should().Be("The vector store is not available (disk full).");
    }

    [Fact]
    public async Task Dispose_StopsTheLiveUpdates()
    {
        // The indexing service is a singleton: a view model still subscribed after its page
        // was evicted would stay reachable, and keep updating rows nobody sees.
        var pending = CreateDocument(3, "notes.txt");
        pending.IndexingStatus = "pending";
        SetupVault(pending);
        _documentService.Setup(service => service.GetDocumentAsync(3)).ReturnsAsync(CreateDocument(3, "notes.txt"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        viewModel.Dispose();
        _indexingService.Raise(service => service.DocumentIndexed += null, _indexingService.Object, 3L);

        viewModel.Documents.Single().IndexingStatus.Should().Be("pending");
        _indexingService.VerifyRemove(service => service.DocumentIndexed -= It.IsAny<EventHandler<long>>(), Times.Once());
        _indexingService.VerifyRemove(
            service => service.DocumentIndexingFailed -= It.IsAny<EventHandler<DocumentIndexingFailedEventArgs>>(),
            Times.Once());
    }

    [Fact]
    public void DocumentDisplayItem_CountChanges_NotifyTheBoundLabels()
    {
        var item = new DocumentDisplayItem();
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.ChunkCount = 12;
        item.PageCount = 3;
        item.WordCount = 4_200;

        changed.Should().Contain(new[]
        {
            nameof(DocumentDisplayItem.ChunkCount),
            nameof(DocumentDisplayItem.PageCount),
            nameof(DocumentDisplayItem.WordCount),
            nameof(DocumentDisplayItem.WordCountFormatted),
        });
        item.WordCountFormatted.Should().Be(4.2.ToString("F1") + "K");
    }

    [Fact]
    public void SelectedDocument_MovingToAnotherDocument_RecordsTheTimeTheFirstWasOpen()
    {
        var temporalIdentity = new Mock<ITemporalIdentityService>();
        var now = new DateTime(2026, 9, 27, 8, 0, 0, DateTimeKind.Utc);
        var viewModel = CreateViewModel(temporalIdentity.Object);
        viewModel.UtcNow = () => now;
        viewModel.ResumeDocumentEngagement();

        viewModel.SelectedDocument = new DocumentDisplayItem { Id = 7 };
        now = now.AddSeconds(42);
        viewModel.SelectedDocument = new DocumentDisplayItem { Id = 8 };

        temporalIdentity.Verify(
            service => service.RecordEngagementAsync(EngagementTargetType.Document, 7, 42, It.IsAny<CancellationToken>()),
            Times.Once);
        temporalIdentity.VerifyNoOtherCalls();
    }

    [Fact]
    public void SelectedDocument_WhileThePageIsOffScreen_RecordsNothing()
    {
        var temporalIdentity = new Mock<ITemporalIdentityService>();
        var now = new DateTime(2026, 9, 27, 8, 0, 0, DateTimeKind.Utc);
        var viewModel = CreateViewModel(temporalIdentity.Object);
        viewModel.UtcNow = () => now;

        viewModel.SelectedDocument = new DocumentDisplayItem { Id = 7 };
        now = now.AddSeconds(42);
        viewModel.SelectedDocument = null;

        temporalIdentity.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PauseDocumentEngagementAsync_RecordsThePreviewedDocument()
    {
        var temporalIdentity = new Mock<ITemporalIdentityService>();
        var now = new DateTime(2026, 9, 27, 8, 0, 0, DateTimeKind.Utc);
        var viewModel = CreateViewModel(temporalIdentity.Object);
        viewModel.UtcNow = () => now;
        viewModel.ResumeDocumentEngagement();
        viewModel.SelectedDocument = new DocumentDisplayItem { Id = 7 };

        now = now.AddSeconds(90);
        await viewModel.PauseDocumentEngagementAsync();

        temporalIdentity.Verify(
            service => service.RecordEngagementAsync(EngagementTargetType.Document, 7, 90, It.IsAny<CancellationToken>()),
            Times.Once);

        // Once paused, closing the preview adds nothing.
        now = now.AddSeconds(30);
        viewModel.SelectedDocument = null;
        temporalIdentity.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DeleteDocumentAsync_OfThePreviewedDocument_RecordsNothingForIt()
    {
        var temporalIdentity = new Mock<ITemporalIdentityService>();
        _documentService.Setup(service => service.DeleteDocumentAsync(7)).Returns(Task.CompletedTask);
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(0);
        var now = new DateTime(2026, 9, 27, 8, 0, 0, DateTimeKind.Utc);
        var viewModel = CreateViewModel(temporalIdentity.Object);
        viewModel.UtcNow = () => now;
        viewModel.ConfirmDeleteAsync = _ => Task.FromResult(true);
        viewModel.ResumeDocumentEngagement();
        viewModel.SelectedDocument = new DocumentDisplayItem { Id = 7, FileName = "plan.pdf" };

        now = now.AddSeconds(60);
        await viewModel.DeleteDocumentCommand.ExecuteAsync(7L);
        viewModel.SelectedDocument = null;

        temporalIdentity.VerifyNoOtherCalls();
    }

    [Fact]
    public void Constructor_WithoutTemporalIdentity_StillPreviewsDocuments()
    {
        var viewModel = CreateViewModel();
        viewModel.ResumeDocumentEngagement();

        viewModel.SelectedDocument = new DocumentDisplayItem { Id = 7 };

        viewModel.IsPreviewOpen.Should().BeTrue();
        viewModel.PauseDocumentEngagementAsync().IsCompletedSuccessfully.Should().BeTrue();
    }

    // Search box
    // The placeholder promised a search by name, content and tags, but only file names were
    // matched. The box now matches file names and tag names; content search lives on the
    // Semantic Search and Ask Your Files pages.

    [Fact]
    public async Task SearchQuery_MatchesTagNamesAsWellAsFileNames()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"), CreateDocument(3, "gamma.txt"));
        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>
            {
                [1] = [new TagEntity { Id = 11, Name = "Research" }],
                [2] = [new TagEntity { Id = 12, Name = "policy" }],
            });
        var viewModel = CreateViewModel();

        viewModel.SearchQuery = "resea";
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.Documents.Select(d => d.FileName).Should().Equal("alpha.md");
        viewModel.Documents.Single().Tags.Should().Equal("Research");

        viewModel.SearchQuery = "BETA";
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.Documents.Select(d => d.FileName).Should().Equal("beta.pdf");

        viewModel.SearchQuery = "summary text that only the content has";
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.Documents.Should().BeEmpty();

        // The tags of every listed document are read, not only of those whose name matched.
        _autoTagService.Verify(
            service => service.GetTagsForDocumentsAsync(It.Is<IReadOnlyList<long>>(ids => ids.Count == 3)),
            Times.AtLeastOnce);
    }

    [Fact]
    public async Task SearchQuery_FiltersTheRowsThatWereRead_WithoutReadingTheVaultAgain()
    {
        // Every letter read all documents and all tags again, on the UI thread.
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        var beta = viewModel.Documents[1];
        _documentService.Invocations.Clear();
        _autoTagService.Invocations.Clear();

        viewModel.SearchQuery = "b";
        viewModel.SearchQuery = "be";
        viewModel.Documents.Should().Equal(beta);

        viewModel.SearchQuery = "nothing is called this";
        viewModel.HasNoMatches.Should().BeTrue();

        viewModel.SearchQuery = string.Empty;
        viewModel.Documents.Select(document => document.FileName).Should().Equal("alpha.md", "beta.pdf");
        _documentService.Invocations.Should().BeEmpty();
        _autoTagService.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task DocumentIndexed_ForARowTheSearchHides_IsShownOnceTheRowIsBack()
    {
        var pending = CreateDocument(1, "alpha.md");
        pending.IndexingStatus = "pending";
        SetupVault(pending, CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetDocumentAsync(1)).ReturnsAsync(CreateDocument(1, "alpha.md"));
        var ui = new QueuedSynchronizationContext();
        var viewModel = CreateViewModelOn(ui);
        await viewModel.InitializeAsync();
        viewModel.SearchQuery = "beta";

        _indexingService.Raise(service => service.DocumentIndexed += null, _indexingService.Object, 1L);
        ui.RunPending();
        viewModel.SearchQuery = string.Empty;

        viewModel.Documents[0].IndexingStatus.Should().Be("completed");
    }

    [Fact]
    public async Task ReadingTheVault_LeavesTheUiThread()
    {
        SetupVault();
        int? readOn = null;
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback(() => readOn = Environment.CurrentManagedThreadId)
            .ReturnsAsync([]);
        using var ui = new SingleThreadSynchronizationContext();

        await ui.RunAsync(() => CreateViewModel().InitializeAsync());

        readOn.Should().NotBeNull().And.NotBe(ui.ThreadId, "SQLite reads on the thread that asks, and the window waits for it");
    }

    [Fact]
    public async Task RefreshCommand_KeepsTheRowsAndTheOpenDocument()
    {
        // A refresh replaced every row, so the open preview showed a document that no longer
        // followed its indexing, and the list lost its place.
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetDocumentAsync(2)).ReturnsAsync(CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        await viewModel.SelectDocumentCommand.ExecuteAsync(2L);
        var rows = viewModel.Documents.ToList();
        var renamed = CreateDocument(2, "beta-final.pdf");
        SetupVault(CreateDocument(1, "alpha.md"), renamed);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.Documents.Should().HaveCount(2);
        viewModel.Documents[0].Should().BeSameAs(rows[0]);
        viewModel.Documents[1].Should().BeSameAs(viewModel.SelectedDocument);
        viewModel.SelectedDocument!.FileName.Should().Be("beta-final.pdf");
    }

    [Fact]
    public async Task SelectDocumentCommand_LightsTheOpenRowOnly()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.SelectDocumentCommand.ExecuteAsync(1L);
        await viewModel.SelectDocumentCommand.ExecuteAsync(2L);
        viewModel.Documents.Where(document => document.IsOpen).Should().Equal(viewModel.Documents[1]);

        viewModel.ClosePreviewCommand.Execute(null);
        viewModel.Documents.Should().OnlyContain(document => !document.IsOpen);
    }

    [Theory]
    [InlineData("budget.pdf", null, "")]
    [InlineData("budget.pdf", "Budget", "")]
    [InlineData("budget.pdf", "BUDGET.PDF", "")]
    [InlineData("budget.pdf", " Budget 2026 ", "Budget 2026")]
    public void DetailLine_SaysTheTitle_UnlessItRepeatsTheFileName(string fileName, string? title, string expected)
    {
        var row = new DocumentDisplayItem { FileName = fileName, ExtractedTitle = title, IndexingStatus = "completed" };

        row.TitleLine.Should().Be(expected);
        row.DetailLine.Should().Be(expected);
    }

    [Fact]
    public void DetailLine_OfAFailedDocument_SaysWhyItFailed()
    {
        var row = new DocumentDisplayItem
        {
            Localization = ReswLocalization.For(),
            FileName = "scan.pdf",
            ExtractedTitle = "Annual report",
            IndexingStatus = "failed",
            IndexingError = "No text could be read."
        };

        row.DetailLine.Should().Be("No text could be read.");
        row.TitleLine.Should().Be("Annual report", "the preview shows the title and the reason apart");
        row.SpokenName.Should().Be("scan.pdf, Failed");
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("QUARTER", true)]
    [InlineData(" plan ", true)]
    [InlineData("finance", true)]
    [InlineData("legal", false)]
    public void MatchesSearch_LooksAtTheFileNameAndTheTagNames(string query, bool expected)
    {
        KnowledgeVaultViewModel.MatchesSearch("quarterly-plan.pdf", ["Finance"], query).Should().Be(expected);
    }

    // Delete confirmation
    // A document, or a whole multi-selection, was deleted the moment the button was pressed.

    [Fact]
    public async Task DeleteDocumentCommand_NamesTheDocument_AndDeletesItOnceConfirmed()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        var requests = new List<DocumentDeletionRequest>();
        viewModel.ConfirmDeleteAsync = request =>
        {
            requests.Add(request);
            return Task.FromResult(true);
        };

        await viewModel.DeleteDocumentCommand.ExecuteAsync(2L);

        requests.Should().Equal(new DocumentDeletionRequest(1, "beta.pdf"));
        _documentService.Verify(service => service.DeleteDocumentAsync(2), Times.Once);
        viewModel.Documents.Select(d => d.Id).Should().Equal(1L);
    }

    [Fact]
    public async Task DeleteDocumentCommand_WhenDeclined_KeepsTheDocument()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ConfirmDeleteAsync = _ => Task.FromResult(false);

        await viewModel.DeleteDocumentCommand.ExecuteAsync(2L);

        _documentService.Verify(service => service.DeleteDocumentAsync(It.IsAny<long>()), Times.Never);
        viewModel.Documents.Should().HaveCount(2);
    }

    [Fact]
    public async Task BulkDeleteCommand_CountsTheSelection_AndDeletesItOnceConfirmed()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"), CreateDocument(3, "gamma.txt"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ToggleDocumentSelectionCommand.Execute(1L);
        viewModel.ToggleDocumentSelectionCommand.Execute(3L);
        var requests = new List<DocumentDeletionRequest>();
        viewModel.ConfirmDeleteAsync = request =>
        {
            requests.Add(request);
            return Task.FromResult(true);
        };

        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        requests.Should().Equal(new DocumentDeletionRequest(2, null));
        _documentService.Verify(
            service => service.BulkDeleteAsync(
                It.Is<IReadOnlyList<long>>(ids => ids.SequenceEqual(new[] { 1L, 3L })),
                It.IsAny<CancellationToken>()),
            Times.Once);
        viewModel.SelectedCount.Should().Be(0);
    }

    [Fact]
    public async Task DeletingDocuments_SaysThatSyncDeletesThemElsewhereToo()
    {
        _sync.Setup(s => s.DeletionReachesOthersAsync(DeletedKinds.Document, new long[] { 2 })).ReturnsAsync(true);
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ToggleDocumentSelectionCommand.Execute(2L);
        var notes = new List<string?>();
        viewModel.ConfirmDeleteAsync = request =>
        {
            notes.Add(request.SyncNote);
            return Task.FromResult(false);
        };

        await viewModel.DeleteDocumentCommand.ExecuteAsync(1L);
        await viewModel.DeleteDocumentCommand.ExecuteAsync(2L);
        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        var note = ReswLocalization.For().GetString("Sync_DeletionNote");
        notes.Should().Equal(null, note, note);
    }

    [Fact]
    public async Task BulkDeleteCommand_WithOneDocumentSelected_NamesIt()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ToggleDocumentSelectionCommand.Execute(2L);
        DocumentDeletionRequest? asked = null;
        viewModel.ConfirmDeleteAsync = request =>
        {
            asked = request;
            return Task.FromResult(false);
        };

        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        asked.Should().Be(new DocumentDeletionRequest(1, "beta.pdf"));
    }

    [Fact]
    public async Task BulkDeleteCommand_WhenDeclined_KeepsTheDocumentsAndTheSelection()
    {
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ToggleDocumentSelectionCommand.Execute(1L);
        viewModel.ToggleDocumentSelectionCommand.Execute(2L);
        viewModel.ConfirmDeleteAsync = _ => Task.FromResult(false);

        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        _documentService.Verify(
            service => service.BulkDeleteAsync(It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        viewModel.SelectedDocumentIds.Should().Equal(1L, 2L);
        viewModel.SelectedCount.Should().Be(2);
    }

    [Fact]
    public async Task DeleteCommands_WithoutAConfirmation_DeleteNothing()
    {
        // No handler, or a dialog that fails to open, is not a yes.
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ToggleDocumentSelectionCommand.Execute(1L);

        await viewModel.DeleteDocumentCommand.ExecuteAsync(2L);
        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        viewModel.ConfirmDeleteAsync = _ => throw new InvalidOperationException("Only a single ContentDialog can be open");
        await viewModel.DeleteDocumentCommand.ExecuteAsync(2L);
        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        _documentService.Verify(service => service.DeleteDocumentAsync(It.IsAny<long>()), Times.Never);
        _documentService.Verify(
            service => service.BulkDeleteAsync(It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        viewModel.Documents.Should().HaveCount(2);
    }

    [Fact]
    public async Task DeletingThePreviewedDocument_ClosesThePreview()
    {
        // The preview stayed open on a document that no longer existed, offering its actions.
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetDocumentAsync(It.IsAny<long>()))
            .ReturnsAsync((long id) => CreateDocument(id, id == 1 ? "alpha.md" : "beta.pdf"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.ConfirmDeleteAsync = _ => Task.FromResult(true);

        await viewModel.SelectDocumentCommand.ExecuteAsync(2L);
        await viewModel.DeleteDocumentCommand.ExecuteAsync(2L);

        viewModel.SelectedDocument.Should().BeNull();
        viewModel.IsPreviewOpen.Should().BeFalse();

        await viewModel.SelectDocumentCommand.ExecuteAsync(1L);
        viewModel.ToggleDocumentSelectionCommand.Execute(1L);
        await viewModel.BulkDeleteCommand.ExecuteAsync(null);

        viewModel.IsPreviewOpen.Should().BeFalse();
    }

    // Indexing failure reason
    // A row said "Failed" and nothing else; the reason was only on the Operations page.

    [Fact]
    public void DocumentDisplayItem_ShowsTheStoredReasonOnlyWhileTheDocumentIsFailed()
    {
        var item = new DocumentDisplayItem { IndexingStatus = "failed", IndexingError = "  No text could be extracted.  " };
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.HasIndexingFailureReason.Should().BeTrue();
        item.IndexingFailureReason.Should().Be("No text could be extracted.");

        item.IndexingStatus = "processing";

        item.HasIndexingFailureReason.Should().BeFalse();
        item.IndexingFailureReason.Should().BeEmpty();
        changed.Should().Contain(new[]
        {
            nameof(DocumentDisplayItem.HasIndexingFailureReason),
            nameof(DocumentDisplayItem.IndexingFailureReason),
        });
    }

    [Fact]
    public void DocumentDisplayItem_FailedWithoutAStoredReason_ShowsNone()
    {
        var item = new DocumentDisplayItem { IndexingStatus = "failed", IndexingError = " " };

        item.HasIndexingFailureReason.Should().BeFalse();
        item.IndexingFailureReason.Should().BeEmpty();
    }

    [Fact]
    public async Task SelectDocumentCommand_BringsTheStoredFailureReasonIntoThePreview()
    {
        // Opening the preview refreshed the status but not the error, so a document that had
        // failed since the list was loaded showed "Failed" with no reason.
        var listed = CreateDocument(4, "scan.pdf");
        listed.IndexingStatus = "pending";
        SetupVault(listed);
        var stored = CreateDocument(4, "scan.pdf");
        stored.IndexingStatus = "failed";
        stored.IndexingError = "No text could be extracted from this file.";
        _documentService.Setup(service => service.GetDocumentAsync(4)).ReturnsAsync(stored);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.SelectDocumentCommand.ExecuteAsync(4L);

        viewModel.SelectedDocument!.IndexingStatusLabel.Should().Be("Failed");
        viewModel.SelectedDocument.IndexingFailureReason.Should().Be("No text could be extracted from this file.");
    }

    // Annotations in the preview

    [Fact]
    public async Task PreviewingADocument_ShowsItsTextAndAnnotations_AndClosingClearsThem()
    {
        var annotations = new Mock<IAnnotationService>();
        annotations.Setup(service => service.GetPassageAsync(2, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AnnotationPassage(20, 0, 3, 1, "Budgets beat heroics."));
        annotations.Setup(service => service.GetAnnotationsForDocumentAsync(2))
            .ReturnsAsync(
            [
                new AnnotationEntity { Id = 5, DocumentId = 2, HighlightedText = "Budgets", Color = "green" }
            ]);
        SetupVault(CreateDocument(1, "alpha.md"), CreateDocument(2, "beta.pdf"));
        _documentService.Setup(service => service.GetDocumentAsync(2)).ReturnsAsync(CreateDocument(2, "beta.pdf"));
        var viewModel = CreateViewModel(annotationService: annotations.Object);
        await viewModel.InitializeAsync();

        await viewModel.SelectDocumentCommand.ExecuteAsync(2L);

        viewModel.Notes.PassageText.Should().Be("Budgets beat heroics.");
        viewModel.Notes.PassageNumber.Should().Be(1);
        viewModel.Notes.PassageCount.Should().Be(3);
        viewModel.Notes.Annotations.Select(a => a.Id).Should().Equal(5L);

        viewModel.ClosePreviewCommand.Execute(null);

        viewModel.Notes.HasPassage.Should().BeFalse();
        viewModel.Notes.Annotations.Should().BeEmpty();
    }

    // What an empty grid means

    [Fact]
    public async Task AFailedReload_KeepsTheRowsAndDoesNotClaimAnEmptyVault()
    {
        SetupVault(CreateDocument(1, "alpha.md"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        SetupVaultRead(() => throw new InvalidOperationException("database is locked"));

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.Documents.Should().ContainSingle();
        viewModel.IsVaultEmpty.Should().BeFalse();
        viewModel.Outcome.Should().Be(
            Outcome.Failed("The documents could not be loaded. Choose Refresh to try again; the log has the reason."));
    }

    [Fact]
    public async Task AVaultThatCouldNotBeRead_IsNotCalledEmpty()
    {
        SetupVault();
        SetupVaultRead(() => throw new InvalidOperationException("database is locked"));
        var viewModel = CreateViewModel();

        await viewModel.InitializeAsync();

        viewModel.Outcome!.IsFailure.Should().BeTrue();
        viewModel.IsVaultEmpty.Should().BeFalse("nobody knows whether it is");
        viewModel.HasNoMatches.Should().BeFalse();
    }

    [Fact]
    public async Task AnEmptyGrid_IsEitherAnEmptyVaultOrFiltersWithoutAMatch()
    {
        SetupVault();
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.IsVaultEmpty.Should().BeTrue();
        viewModel.HasNoMatches.Should().BeFalse();

        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(12L);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.IsVaultEmpty.Should().BeFalse();
        viewModel.HasNoMatches.Should().BeTrue("the vault holds documents, the filters show none");
    }

    // Filters

    [Fact]
    public async Task CollectionOptions_StartWithAllAndCanGoBackToIt()
    {
        SetupVault(CreateDocument(1, "alpha.md"));
        _collectionService.Setup(service => service.GetAllCollectionsAsync())
            .ReturnsAsync([new CollectionEntity { Id = 7, Name = "Research", DocumentCount = 3 }]);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        viewModel.CollectionOptions.Select(option => option.ToString()).Should().Equal("All collections", "Research (3)");
        viewModel.SelectedCollectionOption.Should().Be(viewModel.CollectionOptions[0]);

        viewModel.SelectedCollectionOption = viewModel.CollectionOptions[1];
        viewModel.CollectionFilter.Should().Be(7);

        viewModel.SelectedCollectionOption = null;
        viewModel.CollectionFilter.Should().Be(7, "a drop-down reports null while its entries are replaced");

        viewModel.SelectedCollectionOption = viewModel.CollectionOptions[0];
        viewModel.CollectionFilter.Should().BeNull();
    }

    [Fact]
    public async Task ClearFiltersCommand_LiftsEveryFilterWithOneReload()
    {
        SetupVault(CreateDocument(1, "alpha.md"));
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();
        var typesAskedFor = new ConcurrentQueue<string?>();
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string? fileType, string? _, string? _, long? _, DateTime? _, DateTime? _, string? _, CancellationToken _) =>
                typesAskedFor.Enqueue(fileType))
            .ReturnsAsync(Array.Empty<DocumentEntity>());
        viewModel.FileTypeFilter = "pdf";
        viewModel.StatusFilter = "failed";
        viewModel.TagFilter = "policy";
        viewModel.CollectionFilter = 7;
        viewModel.DateAfterFilter = new DateTime(2026, 1, 1);
        viewModel.HasActiveFilters.Should().BeTrue();

        await viewModel.ClearFiltersCommand.ExecuteAsync(null);

        viewModel.HasActiveFilters.Should().BeFalse();
        viewModel.FileTypeFilter.Should().BeNull();
        viewModel.StatusFilter.Should().BeNull();
        viewModel.TagFilter.Should().BeNull();
        viewModel.CollectionFilter.Should().BeNull();
        viewModel.DateAfterFilter.Should().BeNull();
        typesAskedFor.Count(fileType => fileType is null).Should().Be(
            1, "setting the filters above asked for PDFs each time, and lifting them asks once");
    }

    // Duplicates

    [Fact]
    public async Task ImportWithDedupCommand_NamesEveryFileTheVaultAlreadyHolds()
    {
        SetupVault();
        _documentService.Setup(service => service.CheckForDuplicateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string path, CancellationToken _) => new DuplicateCheckResult
            {
                IsDuplicate = true,
                ExistingFileName = "stored-" + Path.GetFileName(path)
            });
        var viewModel = CreateViewModel();

        await viewModel.ImportWithDedupCommand.ExecuteAsync(new[] { @"C:\in\one.md", @"C:\in\two.md" });

        viewModel.DuplicateWarningMessage.Should().Be("Already in the vault: 2");
        viewModel.DuplicateMatches.Should().Equal(
            "one.md is the same as stored-one.md", "two.md is the same as stored-two.md");
    }

    [Fact]
    public async Task ImportWithDedupCommand_WhileTheQuestionIsOpen_KeepsTheFilesThatAlreadyWait()
    {
        // A second import with duplicates replaced the files waiting for an answer, so the clean
        // files of the first one were never imported, and nothing said so.
        SetupVault();
        _documentService.Setup(service => service.CheckForDuplicateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string path, CancellationToken _) => new DuplicateCheckResult
            {
                IsDuplicate = path.Contains("copy", StringComparison.Ordinal),
                ExistingFileName = "original.md"
            });
        IReadOnlyList<string>? importedPaths = null;
        _documentService.Setup(service => service.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), It.IsAny<bool>(), It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<string> paths, long? _, bool _, IProgress<int>? _, CancellationToken _) => importedPaths = paths)
            .ReturnsAsync(new DocumentImportReport());
        var viewModel = CreateViewModel();

        await viewModel.ImportWithDedupCommand.ExecuteAsync(new[] { @"C:\in\first.md", @"C:\in\copy-1.md" });
        await viewModel.ImportWithDedupCommand.ExecuteAsync(new[] { @"C:\in\second.md", @"C:\in\copy-1.md", @"C:\in\copy-2.md" });

        viewModel.DuplicateWarningMessage.Should().Be("Already in the vault: 2", "a file picked twice is asked about once");
        viewModel.DuplicateMatches.Should().Equal(
            "copy-1.md is the same as original.md", "copy-2.md is the same as original.md");

        await viewModel.SkipDuplicatesCommand.ExecuteAsync(null);

        viewModel.ShowDuplicateWarning.Should().BeFalse();
        importedPaths.Should().Equal(@"C:\in\first.md", @"C:\in\second.md");
    }

    [Fact]
    public async Task DismissDuplicateWarningCommand_LetsGoOfTheFilesThatWaited()
    {
        SetupVault();
        _documentService.Setup(service => service.CheckForDuplicateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string path, CancellationToken _) => new DuplicateCheckResult
            {
                IsDuplicate = path.Contains("copy", StringComparison.Ordinal),
                ExistingFileName = "original.md"
            });
        IReadOnlyList<string>? importedPaths = null;
        _documentService.Setup(service => service.ImportFilesWithReportAsync(
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<long?>(), It.IsAny<bool>(), It.IsAny<IProgress<int>?>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyList<string> paths, long? _, bool _, IProgress<int>? _, CancellationToken _) => importedPaths = paths)
            .ReturnsAsync(new DocumentImportReport());
        var viewModel = CreateViewModel();
        await viewModel.ImportWithDedupCommand.ExecuteAsync(new[] { @"C:\in\first.md", @"C:\in\copy-1.md" });

        viewModel.DismissDuplicateWarningCommand.Execute(null);
        await viewModel.ImportWithDedupCommand.ExecuteAsync(new[] { @"C:\in\second.md", @"C:\in\copy-2.md" });
        await viewModel.ImportAllAnywayCommand.ExecuteAsync(null);

        importedPaths.Should().Equal(@"C:\in\second.md", @"C:\in\copy-2.md");
    }

    // Titles

    [Fact]
    public async Task GenerateTitleCommand_WritesTheTitleFromTheIndexedTextAndStoresIt()
    {
        // The text used to be read from the document's chunks, which that query does not load,
        // so every document was "without text" and no title was ever written.
        SetupVault(CreateDocument(3, "minutes.md"));
        _documentService.Setup(service => service.GetDocumentPreviewTextAsync(3, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("The board met to agree on the budget.");
        _documentService.Setup(service => service.SetExtractedTitleAsync(3, "Board Budget Meeting", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        SetupTitleAnswer("\"Board Budget Meeting\"\n");
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.GenerateTitleCommand.ExecuteAsync(3L);

        viewModel.Outcome.Should().BeNull();
        viewModel.Documents[0].TitleLine.Should().Be("Board Budget Meeting");
        viewModel.Documents[0].IsWritingTitle.Should().BeFalse();
        _documentService.Verify(service => service.SetExtractedTitleAsync(3, "Board Budget Meeting", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GenerateTitleCommand_WithoutIndexedText_SaysSoAndAsksNoModel()
    {
        SetupVault(CreateDocument(3, "scan.pdf"));
        _documentService.Setup(service => service.GetDocumentPreviewTextAsync(3, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.GenerateTitleCommand.ExecuteAsync(3L);

        viewModel.Outcome.Should().Be(Outcome.Failed("A title needs indexed text. Try again once the document is indexed."));
        _aiService.Invocations.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("A Title For A Deleted Document")]
    public async Task GenerateTitleCommand_WhenNothingWasStored_ReportsItAndKeepsTheOldTitle(string answer)
    {
        SetupVault(CreateDocument(3, "minutes.md"));
        _documentService.Setup(service => service.GetDocumentPreviewTextAsync(3, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("The board met.");
        SetupTitleAnswer(answer);
        var viewModel = CreateViewModel();
        await viewModel.InitializeAsync();

        await viewModel.GenerateTitleCommand.ExecuteAsync(3L);

        viewModel.Outcome.Should().Be(Outcome.Failed("The title could not be written. Check that a model is active."));
        viewModel.Documents[0].TitleLine.Should().BeNullOrEmpty();
    }

    private void SetupTitleAnswer(string answer) =>
        _aiService.Setup(service => service.ChatAsync(
                It.IsAny<IReadOnlyList<ChatMessage>>(), It.IsAny<string?>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(answer);

    /// <summary>Replaces what reading the documents does, for a vault set up before.</summary>
    private void SetupVaultRead(Func<IReadOnlyList<DocumentEntity>> read) =>
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult(read()));

    private KnowledgeVaultViewModel CreateViewModel(
        ITemporalIdentityService? temporalIdentity = null,
        IAnnotationService? annotationService = null,
        ILocalizationService? localization = null) =>
        new(
            _documentService.Object,
            _indexingService.Object,
            _aiService.Object,
            _autoTagService.Object,
            _collectionService.Object,
            localization ?? ReswLocalization.For(),
            _workflowLaunchService.Object,
            _operationsDrillInService.Object,
            temporalIdentity ?? Mock.Of<ITemporalIdentityService>(),
            annotationService ?? Mock.Of<IAnnotationService>(),
            _sync.Object);

    /// <summary>Creates the view model with <paramref name="context"/> as its UI context.</summary>
    private KnowledgeVaultViewModel CreateViewModelOn(SynchronizationContext context)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            return CreateViewModel();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// A stand-in for the UI thread: posted work waits in a queue until the test runs it.
    /// </summary>
    private sealed class QueuedSynchronizationContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public int PendingCount => _queue.Count;

        public override void Post(SendOrPostCallback d, object? state) => _queue.Enqueue((d, state));

        public void RunPending()
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (_queue.TryDequeue(out var work))
                {
                    work.Callback(work.State);
                }
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }
    }

    /// <summary>Configures the services a vault load touches, returning the given documents.</summary>
    private void SetupVault(params DocumentEntity[] documents)
    {
        _documentService.Setup(service => service.BulkDeleteAsync(It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _documentService.Setup(service => service.BulkReindexAsync(It.IsAny<IReadOnlyList<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _documentService
            .Setup(service => service.GetAllDocumentsAsync(
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long?>(),
                It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(documents);
        _documentService.Setup(service => service.GetTotalDocumentCountAsync()).ReturnsAsync(documents.Length);
        _documentService.Setup(service => service.GetTotalStorageBytesAsync()).ReturnsAsync(0L);
        _indexingService.Setup(service => service.GetQueueLengthAsync()).ReturnsAsync(0);
        _indexingService.SetupGet(service => service.IsProcessing).Returns(false);
        _autoTagService.Setup(service => service.GetTagsForDocumentsAsync(It.IsAny<IReadOnlyList<long>>()))
            .ReturnsAsync(new Dictionary<long, IReadOnlyList<TagEntity>>());
        _autoTagService.Setup(service => service.GetAllTagsAsync()).ReturnsAsync(Array.Empty<TagEntity>());
        _collectionService.Setup(service => service.GetAllCollectionsAsync()).ReturnsAsync(Array.Empty<CollectionEntity>());
    }

    private static string WriteFile(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "content");
        return path;
    }

    private static DocumentEntity CreateDocument(long id, string fileName)
    {
        return new DocumentEntity
        {
            Id = id,
            FileName = fileName,
            FilePath = $@"C:\docs\{fileName}",
            FileType = Path.GetExtension(fileName).TrimStart('.'),
            ContentHash = $"hash-{id}",
            FileSizeBytes = 1_024,
            ImportedAt = new DateTime(2026, 4, 22, 8, 0, 0, DateTimeKind.Utc),
            FileModifiedAt = new DateTime(2026, 4, 22, 8, 0, 0, DateTimeKind.Utc),
            IndexingStatus = "completed",
            WordCount = 120,
            PageCount = 1
        };
    }
}
